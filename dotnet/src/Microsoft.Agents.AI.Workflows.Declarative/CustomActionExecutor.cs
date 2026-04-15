// Copyright (c) Microsoft. All rights reserved.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI.Workflows.Declarative.Extensions;
using Microsoft.Agents.AI.Workflows.Declarative.Interpreter;
using Microsoft.Agents.AI.Workflows.Declarative.Kit;
using Microsoft.Agents.AI.Workflows.Declarative.PowerFx;
using Microsoft.Agents.ObjectModel;

namespace Microsoft.Agents.AI.Workflows.Declarative;

/// <summary>
/// Public base class for user-defined custom action executors. Subclass this to implement
/// custom YAML action kinds (e.g., <c>kind: RunBusinessProcess</c>).
/// </summary>
/// <remarks>
/// <para>
/// Custom executors are registered via <see cref="DeclarativeWorkflowOptions.CustomActionHandlers"/>
/// keyed by the YAML <c>kind</c> string.
/// </para>
/// <para>
/// Override <see cref="ExecuteActionAsync"/> to implement your business logic.
/// Access YAML properties via <see cref="RawAction"/> and its <c>RawData</c>/<c>ExtensionData</c>.
/// Use <see cref="SetVariableAsync"/> to assign values to workflow variables.
/// </para>
/// </remarks>
public abstract class CustomActionExecutor : Executor<ActionExecutorResult>, IModeledAction
{
    private readonly UnknownDialogAction _action;
    private readonly WorkflowFormulaState _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomActionExecutor"/> class.
    /// </summary>
    /// <param name="context">The action handler context provided during workflow build.</param>
    protected CustomActionExecutor(ActionHandlerContext context)
        : base(ResolveId(context))
    {
        this._action = context.Action;
        this._state = context.State;
        this.ParentId = context.Action.GetParentId() ?? WorkflowActionVisitor.Steps.Root();
    }

    private static string ResolveId(ActionHandlerContext context)
    {
        if (context.Action.Id.Value is { Length: > 0 } id)
        {
            return id;
        }

        if (context.Action.RawData is RecordDataValue raw
            && raw.Properties.TryGetValue("id", out DataValue? idValue)
            && idValue is StringDataValue { Value: { Length: > 0 } rawId })
        {
            return rawId;
        }

        throw new DeclarativeModelException("Custom action is missing required 'id' property.");
    }

    /// <summary>
    /// Gets the raw YAML action model, providing access to <c>RawData</c> and <c>ExtensionData</c>.
    /// </summary>
    protected UnknownDialogAction RawAction => this._action;

    /// <summary>
    /// Gets the parent action ID in the workflow graph.
    /// </summary>
    internal string ParentId { get; }

    /// <inheritdoc/>
    [SendsMessage(typeof(ActionExecutorResult))]
    public override async ValueTask HandleAsync(
        ActionExecutorResult message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        if (this._action.Disabled)
        {
            return;
        }

        await context.RaiseInvocationEventAsync(this._action, message.ExecutorId, cancellationToken).ConfigureAwait(false);

        try
        {
            DeclarativeWorkflowContext declarativeContext = new(context, this._state);
            object? result = await this.ExecuteActionAsync(declarativeContext, cancellationToken).ConfigureAwait(false);
            await context.SendResultMessageAsync(this.Id, result, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"ERROR [{this.Id}] {exception.GetType().Name}\n{exception.Message}");
            throw new DeclarativeActionException($"Unhandled workflow failure - #{this.Id} (Custom)", exception);
        }
        finally
        {
            await context.RaiseCompletionEventAsync(this._action, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Implement your custom action logic here.
    /// </summary>
    /// <param name="context">The workflow execution context.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An optional result object to pass to downstream executors.</returns>
    protected abstract ValueTask<object?> ExecuteActionAsync(
        IWorkflowContext context,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Assigns a value to a workflow variable by path (e.g., <c>"Local.MyVar"</c>).
    /// </summary>
    protected async ValueTask SetVariableAsync(
        string variablePath,
        object? value,
        IWorkflowContext context)
    {
        Microsoft.PowerFx.Types.FormulaValue formulaValue = value switch
        {
            string s => Microsoft.PowerFx.Types.FormulaValue.New(s),
            int i => Microsoft.PowerFx.Types.FormulaValue.New(i),
            double d => Microsoft.PowerFx.Types.FormulaValue.New(d),
            bool b => Microsoft.PowerFx.Types.FormulaValue.New(b),
            null => Microsoft.PowerFx.Types.FormulaValue.NewBlank(),
            _ => Microsoft.PowerFx.Types.FormulaValue.New(value.ToString()!),
        };

        await context.QueueStateUpdateAsync(PropertyPath.Create(variablePath), formulaValue).ConfigureAwait(false);
    }
}
