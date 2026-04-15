// Copyright (c) Microsoft. All rights reserved.

using Microsoft.Agents.AI.Workflows.Declarative.Interpreter;
using Microsoft.Agents.AI.Workflows.Declarative.PowerFx;
using Microsoft.Agents.ObjectModel;

namespace Microsoft.Agents.AI.Workflows.Declarative;

/// <summary>
/// Factory for creating custom action executors that override default executor construction
/// for existing YAML action types (e.g., <c>InvokeAzureAgent</c>).
/// </summary>
/// <remarks>
/// Register an implementation on <see cref="DeclarativeWorkflowOptions.CustomActionExecutorFactory"/>
/// to intercept executor creation during workflow build. Return <see langword="null"/> from
/// <see cref="TryCreate"/> to fall through to the default executor for that action type.
/// </remarks>
internal interface ICustomActionExecutorFactory
{
    /// <summary>
    /// Attempts to create a custom executor for the given action.
    /// </summary>
    /// <param name="action">The deserialized YAML action model.</param>
    /// <param name="agentProvider">The agent provider from workflow options.</param>
    /// <param name="state">The workflow formula state.</param>
    /// <returns>
    /// A custom <see cref="DeclarativeActionExecutor"/> if this factory handles the action;
    /// otherwise <see langword="null"/> to use the default executor.
    /// </returns>
    DeclarativeActionExecutor? TryCreate(
        DialogAction action,
        ResponseAgentProvider agentProvider,
        WorkflowFormulaState state
    );
}
