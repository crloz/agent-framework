// Copyright (c) Microsoft. All rights reserved.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace Microsoft.Agents.AI.Workflows.Declarative;

/// <summary>
/// Decorator over <see cref="ResponseAgentProvider"/> that caches agent invocation results.
/// The cache key is produced by <see cref="IAgentInvocationCacheKeyBuilder"/> (by default, agent ID only).
/// On subsequent calls with the same key, the cached response is replayed without calling the underlying provider.
/// </summary>
public sealed class CachingAgentProviderDecorator : ResponseAgentProvider
{
    private readonly ResponseAgentProvider _inner;
    private readonly IAgentInvocationCacheKeyBuilder _keyBuilder;
    private readonly ConcurrentDictionary<string, List<AgentResponseUpdate>> _cache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CachingAgentProviderDecorator"/> class.
    /// </summary>
    /// <param name="inner">The underlying agent provider to delegate to on cache miss.</param>
    public CachingAgentProviderDecorator(ResponseAgentProvider inner)
        : this(inner, AgentIdOnlyAgentInvocationCacheKeyBuilder.Instance) { }

    /// <summary>
    /// Initializes a new instance of the <see cref="CachingAgentProviderDecorator"/> class with a custom cache key builder.
    /// </summary>
    /// <param name="inner">The underlying agent provider to delegate to on cache miss.</param>
    /// <param name="keyBuilder">Builds the cache key for each invocation. Use <see cref="GetCacheKey"/> with the same arguments when calling <see cref="IsCached"/> or <see cref="Evict"/>.</param>
    public CachingAgentProviderDecorator(ResponseAgentProvider inner, IAgentInvocationCacheKeyBuilder keyBuilder)
    {
        this._inner = inner;
        this._keyBuilder = keyBuilder;
    }

    /// <summary>
    /// Computes the cache key for an invocation using the configured key builder.
    /// </summary>
    public string GetCacheKey(
        string agentId,
        string? agentVersion,
        string? conversationId,
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments) =>
        this._keyBuilder.Build(agentId, agentVersion, conversationId, messages, inputArguments);

    /// <summary>
    /// Gets the number of cached agent responses.
    /// </summary>
    public int CacheCount => this._cache.Count;

    /// <summary>
    /// Returns <see langword="true"/> if a cached response exists for the given cache key
    /// (the same string <see cref="GetCacheKey"/> returns for that invocation; with the default key builder, the cache key is the agent ID).
    /// </summary>
    public bool IsCached(string cacheKey) => this._cache.ContainsKey(cacheKey);

    /// <summary>
    /// Clears all cached agent responses.
    /// </summary>
    public void ClearCache() => this._cache.Clear();

    /// <summary>
    /// Removes a single cached entry for the given cache key (see <see cref="GetCacheKey"/>).
    /// </summary>
    public bool Evict(string cacheKey) => this._cache.TryRemove(cacheKey, out _);

    /// <inheritdoc/>
    public override Task<string> CreateConversationAsync(
        CancellationToken cancellationToken = default
    ) => this._inner.CreateConversationAsync(cancellationToken);

    /// <inheritdoc/>
    public override Task<ChatMessage> CreateMessageAsync(
        string conversationId,
        ChatMessage conversationMessage,
        CancellationToken cancellationToken = default
    ) => this._inner.CreateMessageAsync(conversationId, conversationMessage, cancellationToken);

    /// <inheritdoc/>
    public override Task<ChatMessage> GetMessageAsync(
        string conversationId,
        string messageId,
        CancellationToken cancellationToken = default
    ) => this._inner.GetMessageAsync(conversationId, messageId, cancellationToken);

    /// <inheritdoc/>
    public override IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId,
        int? limit = null,
        string? after = null,
        string? before = null,
        bool newestFirst = false,
        CancellationToken cancellationToken = default
    ) =>
        this._inner.GetMessagesAsync(
            conversationId,
            limit,
            after,
            before,
            newestFirst,
            cancellationToken
        );

    /// <inheritdoc/>
    public override async IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId,
        string? agentVersion,
        string? conversationId,
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string cacheKey = this._keyBuilder.Build(
            agentId,
            agentVersion,
            conversationId,
            messages,
            inputArguments);

        if (this._cache.TryGetValue(cacheKey, out List<AgentResponseUpdate>? cached))
        {
            foreach (AgentResponseUpdate update in cached)
            {
                yield return update;
            }

            yield break;
        }

        List<AgentResponseUpdate> collected = [];
        await foreach (
            AgentResponseUpdate update in this
                ._inner.InvokeAgentAsync(
                    agentId,
                    agentVersion,
                    conversationId,
                    messages,
                    inputArguments,
                    cancellationToken
                )
                .ConfigureAwait(false)
        )
        {
            collected.Add(update);
            yield return update;
        }

        this._cache.TryAdd(cacheKey, collected);
    }
}
