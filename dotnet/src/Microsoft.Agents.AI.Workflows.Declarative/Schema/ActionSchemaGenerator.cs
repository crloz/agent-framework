// Copyright (c) Microsoft. All rights reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Agents.ObjectModel;

namespace Microsoft.Agents.AI.Workflows.Declarative.Schema;

/// <summary>
/// Generates JSON Schema representations for built-in and custom YAML action types.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Reflection-based schema generation for design-time use.")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Reflection-based schema generation for design-time use.")]
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Reflection-based schema generation for design-time use.")]
public static class ActionSchemaGenerator
{
    private static readonly HashSet<string> SkipProperties =
        ["Diagnostics", "ExtensionData", "ConversationOutcome", "ConversationOutcomeIsDefaultValue", "DisabledIsDefaultValue"];

    /// <summary>
    /// Generates JSON Schema for a built-in <see cref="DialogAction"/> type by inspecting its Builder.
    /// </summary>
    public static JsonObject GenerateSchema(Type dialogActionType)
    {
        Type? builderType = dialogActionType.GetNestedType("Builder", BindingFlags.Public);
        if (builderType is null)
        {
            throw new ArgumentException($"Type {dialogActionType.Name} does not have a Builder inner class.");
        }

        string kindName = dialogActionType.Name;
        JsonObject schema = new()
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = kindName,
            ["description"] = $"Schema for YAML action kind: {kindName}",
            ["type"] = "object",
        };

        JsonObject properties = [];
        List<string> required = ["kind", "id"];

        properties["kind"] = new JsonObject { ["type"] = "string", ["const"] = kindName };
        properties["id"] = new JsonObject { ["type"] = "string", ["description"] = "Unique action identifier" };

        CollectProperties(builderType, properties, new HashSet<Type>());

        schema["properties"] = properties;
        schema["required"] = new JsonArray(required.Select(r => JsonValue.Create(r)).ToArray<JsonNode?>());

        return schema;
    }

    /// <summary>
    /// Generates JSON Schema for a custom action kind with arbitrary properties.
    /// </summary>
    public static JsonObject GenerateCustomSchema(
        string kindName,
        IDictionary<string, JsonObject>? properties = null,
        IEnumerable<string>? requiredProperties = null)
    {
        JsonObject schema = new()
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["title"] = kindName,
            ["description"] = $"Schema for custom YAML action kind: {kindName}",
            ["type"] = "object",
        };

        JsonObject props = [];
        props["kind"] = new JsonObject { ["type"] = "string", ["const"] = kindName };
        props["id"] = new JsonObject { ["type"] = "string", ["description"] = "Unique action identifier" };

        if (properties is not null)
        {
            foreach (var kvp in properties)
            {
                props[kvp.Key] = kvp.Value.DeepClone().AsObject();
            }
        }

        List<string> required = ["kind", "id"];
        if (requiredProperties is not null)
        {
            required.AddRange(requiredProperties);
        }

        schema["properties"] = props;
        schema["required"] = new JsonArray(required.Select(r => JsonValue.Create(r)).ToArray<JsonNode?>());
        schema["additionalProperties"] = true;

        return schema;
    }

    /// <summary>
    /// Generates schemas for all built-in supported <see cref="DialogAction"/> types.
    /// </summary>
    public static IDictionary<string, JsonObject> GenerateAllBuiltInSchemas()
    {
        Type dialogActionType = typeof(DialogAction);
        Assembly asm = dialogActionType.Assembly;

        return asm.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract
                        && dialogActionType.IsAssignableFrom(t)
                        && t.GetNestedType("Builder", BindingFlags.Public) is not null
                        && t != typeof(UnknownDialogAction))
            .OrderBy(t => t.Name)
            .ToDictionary(t => t.Name, GenerateSchema);
    }

    private static void CollectProperties(Type builderType, JsonObject target, HashSet<Type> visited)
    {
        if (!visited.Add(builderType))
        {
            return;
        }

        Type? current = builderType;
        while (current is not null && current != typeof(object))
        {
            foreach (System.Reflection.PropertyInfo prop in current.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (SkipProperties.Contains(prop.Name))
                {
                    continue;
                }

                string yamlKey = ToCamelCase(prop.Name);
                if (target.ContainsKey(yamlKey))
                {
                    continue;
                }

                target[yamlKey] = MapPropertyToSchema(prop);
            }

            current = current.BaseType;
        }
    }

    private static JsonObject MapPropertyToSchema(System.Reflection.PropertyInfo prop)
    {
        Type propType = prop.PropertyType;
        string ownerName = propType.DeclaringType?.Name ?? "";

        if (IsExpressionBuilder(propType))
        {
            return MapExpressionType(ownerName);
        }

        if (propType.Name == "Builder" && propType.DeclaringType is not null)
        {
            return MapNestedBuilder(propType);
        }

        return MapClrType(propType);
    }

    private static bool IsExpressionBuilder(Type type) =>
        type.DeclaringType is not null
        && type.Name == "Builder"
        && (type.DeclaringType.Name.EndsWith("Expression", StringComparison.Ordinal)
            || type.DeclaringType.Name == "ActivityTemplate"
            || type.DeclaringType.Name == "MessageActivityTemplate");

    private static JsonObject MapExpressionType(string ownerName)
    {
        JsonObject schema = ownerName switch
        {
            "StringExpression" => new() { ["description"] = "String literal or PowerFx expression (=...)" },
            "BoolExpression" => new() { ["description"] = "Boolean literal or PowerFx expression (=...)" },
            "NumberExpression" => new() { ["description"] = "Number literal or PowerFx expression (=...)" },
            "IntExpression" => new() { ["description"] = "Integer literal or PowerFx expression (=...)" },
            "ValueExpression" => new() { ["description"] = "Any value, variable path, or PowerFx expression (=...)" },
            "DialogExpression" => new() { ["description"] = "Dialog reference or expression" },
            _ => new() { ["description"] = $"{ownerName} value or expression" },
        };

        schema["oneOf"] = new JsonArray(
            new JsonObject { ["type"] = "string" },
            new JsonObject { ["type"] = "number" },
            new JsonObject { ["type"] = "boolean" }
        );

        return schema;
    }

    private static JsonObject MapNestedBuilder(Type builderType)
    {
        string typeName = builderType.DeclaringType!.Name;
        JsonObject schema = new()
        {
            ["type"] = "object",
            ["description"] = typeName,
        };

        JsonObject nested = [];
        CollectProperties(builderType, nested, new HashSet<Type>());
        if (nested.Count > 0)
        {
            schema["properties"] = nested;
        }

        return schema;
    }

    private static JsonObject MapClrType(Type type)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;

        if (underlying == typeof(string) || underlying.Name == "ActionId" || underlying.Name.Contains("Id", StringComparison.Ordinal))
        {
            return new JsonObject { ["type"] = "string" };
        }

        if (underlying == typeof(bool))
        {
            return new JsonObject { ["type"] = "boolean" };
        }

        if (underlying == typeof(int) || underlying == typeof(long) || underlying == typeof(double) || underlying == typeof(float) || underlying == typeof(decimal))
        {
            return new JsonObject { ["type"] = "number" };
        }

        if (underlying.Name == "PropertyPath" || underlying.Name == "InitializablePropertyPath")
        {
            return new JsonObject { ["type"] = "string", ["description"] = "Variable path (e.g. Local.MyVar)" };
        }

        if (underlying.IsGenericType && (underlying.GetGenericTypeDefinition().Name.StartsWith("IList", StringComparison.Ordinal) || underlying.GetGenericTypeDefinition().Name.StartsWith("IDictionary", StringComparison.Ordinal)))
        {
            if (underlying.GetGenericTypeDefinition().Name.StartsWith("IDictionary", StringComparison.Ordinal))
            {
                return new JsonObject { ["type"] = "object", ["description"] = "Key-value pairs", ["additionalProperties"] = true };
            }

            return new JsonObject { ["type"] = "array" };
        }

        if (underlying.Name.EndsWith("Wrapper", StringComparison.Ordinal))
        {
            return new JsonObject { ["type"] = "string", ["description"] = underlying.Name.Replace("Wrapper", "") };
        }

        return new JsonObject { ["type"] = "string", ["description"] = underlying.Name };
    }

    private static string ToCamelCase(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
