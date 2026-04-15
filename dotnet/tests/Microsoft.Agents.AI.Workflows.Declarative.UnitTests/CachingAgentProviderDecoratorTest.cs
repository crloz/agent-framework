// Copyright (c) Microsoft. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Moq;

namespace Microsoft.Agents.AI.Workflows.Declarative.UnitTests;

/// <summary>
/// Tests for <see cref="CachingAgentProviderDecorator"/>.
/// </summary>
public sealed class CachingAgentProviderDecoratorTest
{
    [Fact]
    public async Task FirstCall_DelegatesToInner()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        AgentResponseUpdate expectedUpdate = new(ChatRole.Assistant, "hello from agent");
        SetupInvokeAgent(mockProvider, "agent-1", expectedUpdate);

        CachingAgentProviderDecorator sut = new(mockProvider.Object);

        // Act
        List<AgentResponseUpdate> updates = await CollectUpdatesAsync(sut, "agent-1");

        // Assert
        Assert.Single(updates);
        Assert.Equal("hello from agent", updates[0].Text);
        Assert.True(sut.IsCached("agent-1"));
        Assert.Equal(1, sut.CacheCount);
    }

    [Fact]
    public async Task SecondCall_ReturnsCachedResult_DoesNotCallInner()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        AgentResponseUpdate expectedUpdate = new(ChatRole.Assistant, "cached response");
        SetupInvokeAgent(mockProvider, "agent-1", expectedUpdate);

        CachingAgentProviderDecorator sut = new(mockProvider.Object);

        // Act — first call populates cache
        await CollectUpdatesAsync(sut, "agent-1");

        // Act — second call should use cache
        List<AgentResponseUpdate> secondCallUpdates = await CollectUpdatesAsync(sut, "agent-1");

        // Assert
        Assert.Single(secondCallUpdates);
        Assert.Equal("cached response", secondCallUpdates[0].Text);

        mockProvider.Verify(
            p => p.InvokeAgentAsync(
                "agent-1",
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<IEnumerable<ChatMessage>?>(),
                It.IsAny<IDictionary<string, object?>?>(),
                It.IsAny<CancellationToken>()),
            Times.Once,
            "Inner provider should be called exactly once; second call should hit cache.");
    }

    [Fact]
    public async Task DifferentAgents_CachedIndependently()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        SetupInvokeAgent(mockProvider, "agent-A", new AgentResponseUpdate(ChatRole.Assistant, "response A"));
        SetupInvokeAgent(mockProvider, "agent-B", new AgentResponseUpdate(ChatRole.Assistant, "response B"));

        CachingAgentProviderDecorator sut = new(mockProvider.Object);

        // Act
        List<AgentResponseUpdate> updatesA = await CollectUpdatesAsync(sut, "agent-A");
        List<AgentResponseUpdate> updatesB = await CollectUpdatesAsync(sut, "agent-B");

        // Assert
        Assert.Equal("response A", updatesA.Single().Text);
        Assert.Equal("response B", updatesB.Single().Text);
        Assert.Equal(2, sut.CacheCount);
    }

    [Fact]
    public async Task Evict_RemovesSingleEntry()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        SetupInvokeAgent(mockProvider, "agent-1", new AgentResponseUpdate(ChatRole.Assistant, "v1"));

        CachingAgentProviderDecorator sut = new(mockProvider.Object);
        await CollectUpdatesAsync(sut, "agent-1");
        Assert.True(sut.IsCached("agent-1"));

        // Act
        bool evicted = sut.Evict("agent-1");

        // Assert
        Assert.True(evicted);
        Assert.False(sut.IsCached("agent-1"));
        Assert.Equal(0, sut.CacheCount);
    }

    [Fact]
    public async Task ClearCache_RemovesAllEntries()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        SetupInvokeAgent(mockProvider, "agent-A", new AgentResponseUpdate(ChatRole.Assistant, "a"));
        SetupInvokeAgent(mockProvider, "agent-B", new AgentResponseUpdate(ChatRole.Assistant, "b"));

        CachingAgentProviderDecorator sut = new(mockProvider.Object);
        await CollectUpdatesAsync(sut, "agent-A");
        await CollectUpdatesAsync(sut, "agent-B");
        Assert.Equal(2, sut.CacheCount);

        // Act
        sut.ClearCache();

        // Assert
        Assert.Equal(0, sut.CacheCount);
    }

    [Fact]
    public async Task AfterEvict_NextCall_DelegatesToInnerAgain()
    {
        // Arrange
        int callCount = 0;
        MockAgentProvider mockProvider = new();
        mockProvider
            .Setup(p => p.InvokeAgentAsync(
                "agent-1",
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<IEnumerable<ChatMessage>?>(),
                It.IsAny<IDictionary<string, object?>?>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                callCount++;
                return ToAsyncEnumerableAsync(new AgentResponseUpdate(ChatRole.Assistant, $"call-{callCount}"));
            });

        CachingAgentProviderDecorator sut = new(mockProvider.Object);

        // Act
        List<AgentResponseUpdate> first = await CollectUpdatesAsync(sut, "agent-1");
        Assert.Equal("call-1", first.Single().Text);

        sut.Evict("agent-1");
        List<AgentResponseUpdate> second = await CollectUpdatesAsync(sut, "agent-1");

        // Assert
        Assert.Equal("call-2", second.Single().Text);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task CustomKeyBuilder_SameAgentDifferentConversation_TwoCacheEntries()
    {
        MockAgentProvider mockProvider = new();
        int innerCalls = 0;
        mockProvider
            .Setup(p => p.InvokeAgentAsync(
                "agent-1",
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<IEnumerable<ChatMessage>?>(),
                It.IsAny<IDictionary<string, object?>?>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                innerCalls++;
                return ToAsyncEnumerableAsync(new AgentResponseUpdate(ChatRole.Assistant, $"call-{innerCalls}"));
            });

        CachingAgentProviderDecorator sut = new(mockProvider.Object, new AgentConversationCacheKeyBuilder());

        await CollectUpdatesAsync(sut, "agent-1", conversationId: "conv-a");
        await CollectUpdatesAsync(sut, "agent-1", conversationId: "conv-b");
        List<AgentResponseUpdate> replayA = await CollectUpdatesAsync(sut, "agent-1", conversationId: "conv-a");

        Assert.Equal(2, innerCalls);
        Assert.Equal(2, sut.CacheCount);
        Assert.Equal("call-1", replayA.Single().Text);
    }

    [Fact]
    public async Task PassthroughMethods_DelegateToInner()
    {
        // Arrange
        MockAgentProvider mockProvider = new();
        CachingAgentProviderDecorator sut = new(mockProvider.Object);

        // Act
        string conversationId = await sut.CreateConversationAsync();

        // Assert
        Assert.NotNull(conversationId);
        Assert.Contains(conversationId, mockProvider.ExistingConversationIds);
    }

    private static void SetupInvokeAgent(MockAgentProvider mockProvider, string agentId, AgentResponseUpdate update)
    {
        mockProvider
            .Setup(p => p.InvokeAgentAsync(
                agentId,
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<IEnumerable<ChatMessage>?>(),
                It.IsAny<IDictionary<string, object?>?>(),
                It.IsAny<CancellationToken>()))
            .Returns(ToAsyncEnumerableAsync(update));
    }

    private static async Task<List<AgentResponseUpdate>> CollectUpdatesAsync(
        CachingAgentProviderDecorator provider,
        string agentId,
        string? conversationId = null)
    {
        List<AgentResponseUpdate> updates = [];
        await foreach (AgentResponseUpdate update in provider.InvokeAgentAsync(agentId, null, conversationId, null, null))
        {
            updates.Add(update);
        }

        return updates;
    }

    private sealed class AgentConversationCacheKeyBuilder : IAgentInvocationCacheKeyBuilder
    {
        public string Build(
            string agentId,
            string? agentVersion,
            string? conversationId,
            IEnumerable<ChatMessage>? messages,
            IDictionary<string, object?>? inputArguments) =>
            $"{agentId}\u001f{conversationId ?? ""}";
    }

    private static async IAsyncEnumerable<AgentResponseUpdate> ToAsyncEnumerableAsync(AgentResponseUpdate update)
    {
        yield return update;
        await Task.CompletedTask;
    }
}
