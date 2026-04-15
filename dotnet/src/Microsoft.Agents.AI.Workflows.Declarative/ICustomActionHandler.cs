// Copyright (c) Microsoft. All rights reserved.

using System.Text.Json.Nodes;
using Microsoft.Agents.AI.Workflows.Declarative.PowerFx;
using Microsoft.Agents.ObjectModel;

namespace Microsoft.Agents.AI.Workflows.Declarative;

/// <summary>
/// Provides the context needed to construct a custom executor for an unknown YAML action kind.
/// </summary>
public sealed class ActionHandlerContext
{
    internal ActionHandlerContext(
        UnknownDialogAction action,
        ResponseAgentProvider agentProvider,
        WorkflowFormulaState state,
        DeclarativeWorkflowOptions options)
    {
        this.Action = action;
        this.AgentProvider = agentProvider;
        this.State = state;
        this.Options = options;
    }

    /// <summary>
    /// The deserialized YAML action (unknown kind). Use <c>RawData</c>
    /// and <c>ExtensionData</c> to access arbitrary YAML properties.
    /// </summary>
    public UnknownDialogAction Action { get; }

    /// <summary>
    /// The configured agent provider.
    /// </summary>
    public ResponseAgentProvider AgentProvider { get; }

    /// <summary>
    /// The workflow formula state for PowerFx variable access.
    /// </summary>
    internal WorkflowFormulaState State { get; }

    /// <summary>
    /// The full workflow options.
    /// </summary>
    internal DeclarativeWorkflowOptions Options { get; }
}

/// <summary>
/// Handles an unknown YAML action kind by creating and returning the appropriate executor.
/// Register implementations via <see cref="DeclarativeWorkflowOptions.CustomActionHandlers"/>.
/// </summary>
public interface ICustomActionHandler
{
    /// <summary>
    /// Creates a <see cref="CustomActionExecutor"/> for the given unknown action.
    /// </summary>
    /// <param name="context">Context containing the action model, provider, and state.</param>
    /// <returns>The executor to wire into the workflow graph.</returns>
    CustomActionExecutor Create(ActionHandlerContext context);
}

/// <summary>
/// Optional JSON Schema for a custom YAML action kind (design-time / UI). Implement alongside <see cref="ICustomActionHandler"/>.
/// </summary>
public interface ICustomActionHandlerSchema
{
    /// <summary>Returns the JSON Schema for this handler's YAML properties, or <see langword="null"/> to skip.</summary>
    JsonObject? GetSchema();
}

/// <summary>
/// Helpers for optional custom-action schema discovery.
/// </summary>
public static class CustomActionHandlerSchemaExtensions
{
    /// <summary>
    /// Returns schema from <see cref="ICustomActionHandlerSchema"/> when implemented; otherwise <see langword="null"/>.
    /// </summary>
    public static JsonObject? GetSchema(this ICustomActionHandler handler) =>
        (handler as ICustomActionHandlerSchema)?.GetSchema();
}
