// Copyright (c) Microsoft. All rights reserved.

using System.Collections.Generic;
using Microsoft.Extensions.AI;

namespace Microsoft.Agents.AI.Workflows.Declarative;

/// <summary>
/// Builds a cache key for a single <see cref="ResponseAgentProvider.InvokeAgentAsync"/> call.
/// </summary>
public interface IAgentInvocationCacheKeyBuilder
{
    /// <summary>
    /// Produces a stable cache key for the given invocation parameters.
    /// </summary>
    string Build(
        string agentId,
        string? agentVersion,
        string? conversationId,
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments);
}

/// <summary>
/// Key builder that uses the <c>agentId</c> argument only (same behavior as the original decorator).
/// </summary>
public sealed class AgentIdOnlyAgentInvocationCacheKeyBuilder : IAgentInvocationCacheKeyBuilder
{
    /// <summary>
    /// Shared instance for the default keying strategy.
    /// </summary>
    public static AgentIdOnlyAgentInvocationCacheKeyBuilder Instance { get; } = new();

    private AgentIdOnlyAgentInvocationCacheKeyBuilder() { }

    /// <inheritdoc/>
    public string Build(
        string agentId,
        string? agentVersion,
        string? conversationId,
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments) => agentId;
}
