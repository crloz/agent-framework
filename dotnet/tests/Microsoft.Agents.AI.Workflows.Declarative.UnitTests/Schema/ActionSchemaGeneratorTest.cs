// Copyright (c) Microsoft. All rights reserved.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Agents.AI.Workflows.Declarative.Schema;
using Microsoft.Agents.ObjectModel;

namespace Microsoft.Agents.AI.Workflows.Declarative.UnitTests.Schema;

/// <summary>
/// Tests for <see cref="ActionSchemaGenerator"/>.
/// </summary>
public sealed class ActionSchemaGeneratorTest(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    [Fact]
    public void GenerateSchema_InvokeAzureAgent_HasExpectedStructure()
    {
        // Act
        JsonObject schema = ActionSchemaGenerator.GenerateSchema(typeof(InvokeAzureAgent));

        // Assert
        string json = schema.ToJsonString(PrettyJson);
        output.WriteLine(json);

        Assert.Equal("InvokeAzureAgent", schema["title"]?.GetValue<string>());
        var props = schema["properties"]!.AsObject();

        Assert.True(props.ContainsKey("kind"));
        Assert.Equal("InvokeAzureAgent", props["kind"]!["const"]!.GetValue<string>());
        Assert.True(props.ContainsKey("id"));
        Assert.True(props.ContainsKey("agent"));
        Assert.True(props.ContainsKey("conversationId"));
        Assert.True(props.ContainsKey("input"));
        Assert.True(props.ContainsKey("output"));

        var agent = props["agent"]!.AsObject();
        Assert.Equal("object", agent["type"]!.GetValue<string>());
        Assert.True(agent["properties"]!.AsObject().ContainsKey("name"));
    }

    [Fact]
    public void GenerateSchema_SetVariable_HasVariableAndValue()
    {
        // Act
        JsonObject schema = ActionSchemaGenerator.GenerateSchema(typeof(SetVariable));
        string json = schema.ToJsonString(PrettyJson);
        output.WriteLine(json);

        // Assert
        var props = schema["properties"]!.AsObject();
        Assert.True(props.ContainsKey("variable"));
        Assert.True(props.ContainsKey("value"));
        Assert.Equal("string", props["variable"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void GenerateSchema_SendActivity_HasActivity()
    {
        // Act
        JsonObject schema = ActionSchemaGenerator.GenerateSchema(typeof(SendActivity));
        string json = schema.ToJsonString(PrettyJson);
        output.WriteLine(json);

        // Assert
        var props = schema["properties"]!.AsObject();
        Assert.True(props.ContainsKey("activity"));
    }

    [Fact]
    public void GenerateSchema_InvokeMcpTool_HasToolProperties()
    {
        // Act
        JsonObject schema = ActionSchemaGenerator.GenerateSchema(typeof(InvokeMcpTool));
        string json = schema.ToJsonString(PrettyJson);
        output.WriteLine(json);

        // Assert
        var props = schema["properties"]!.AsObject();
        Assert.True(props.ContainsKey("toolName"));
        Assert.True(props.ContainsKey("serverUrl"));
        Assert.True(props.ContainsKey("arguments"));
        Assert.True(props.ContainsKey("requireApproval"));
    }

    [Fact]
    public void GenerateAllBuiltInSchemas_ReturnsNonEmpty()
    {
        // Act
        IDictionary<string, JsonObject> schemas = ActionSchemaGenerator.GenerateAllBuiltInSchemas();

        // Assert
        output.WriteLine($"Generated {schemas.Count} schemas:");
        foreach (string kind in schemas.Keys)
        {
            output.WriteLine($"  - {kind}");
        }

        Assert.True(schemas.Count > 20, $"Expected >20 schemas, got {schemas.Count}");
        Assert.True(schemas.ContainsKey("InvokeAzureAgent"));
        Assert.True(schemas.ContainsKey("SetVariable"));
        Assert.True(schemas.ContainsKey("SendActivity"));
        Assert.True(schemas.ContainsKey("ConditionGroup"));
        Assert.True(schemas.ContainsKey("Foreach"));
        Assert.True(schemas.ContainsKey("InvokeMcpTool"));
        Assert.False(schemas.ContainsKey("UnknownDialogAction"));
    }

    [Fact]
    public void GenerateCustomSchema_ProducesValidSchema()
    {
        // Arrange
        var properties = new Dictionary<string, JsonObject>
        {
            ["processName"] = new JsonObject { ["type"] = "string", ["description"] = "Name of the business process to run" },
            ["timeout"] = new JsonObject { ["type"] = "integer", ["description"] = "Timeout in seconds" },
            ["retryOnFailure"] = new JsonObject { ["type"] = "boolean" },
            ["output"] = new JsonObject { ["type"] = "string", ["description"] = "Variable path for result (e.g. Local.Result)" },
            ["config"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["region"] = new JsonObject { ["type"] = "string" },
                    ["priority"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("low", "medium", "high") },
                },
            },
        };

        // Act
        JsonObject schema = ActionSchemaGenerator.GenerateCustomSchema(
            "RunBusinessProcess",
            properties,
            requiredProperties: ["processName"]);

        string json = schema.ToJsonString(PrettyJson);
        output.WriteLine(json);

        // Assert
        Assert.Equal("RunBusinessProcess", schema["title"]?.GetValue<string>());
        var props = schema["properties"]!.AsObject();
        Assert.True(props.ContainsKey("kind"));
        Assert.True(props.ContainsKey("id"));
        Assert.True(props.ContainsKey("processName"));
        Assert.True(props.ContainsKey("timeout"));
        Assert.True(props.ContainsKey("config"));

        var required = schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Contains("kind", required);
        Assert.Contains("id", required);
        Assert.Contains("processName", required);
    }
}
