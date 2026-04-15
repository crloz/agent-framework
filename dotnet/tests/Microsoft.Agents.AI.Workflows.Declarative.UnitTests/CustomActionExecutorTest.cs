// Copyright (c) Microsoft. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.ObjectModel;
using Microsoft.Extensions.AI;
using Moq;

namespace Microsoft.Agents.AI.Workflows.Declarative.UnitTests;

/// <summary>
/// Tests for the custom action handler extensibility (unknown YAML kinds).
/// </summary>
public sealed class CustomActionExecutorTest(ITestOutputHelper output) : WorkflowTest(output)
{
    [Fact]
    public async Task CustomKind_ReadsYamlConfigAndSetsOutputAsync()
    {
        // Arrange
        RunBusinessProcessCapture capture = new();
        RunBusinessProcessHandler handler = new(capture);

        using StreamReader yamlReader = File.OpenText(Path.Combine("Workflows", "CustomAction.yaml"));
        Mock<ResponseAgentProvider> mockProvider = CreateMockProvider();
        DeclarativeWorkflowOptions options = new(mockProvider.Object)
        {
            LoggerFactory = this.Output,
            CustomActionHandlers = new Dictionary<string, ICustomActionHandler>
            {
                ["RunBusinessProcess"] = handler,
            },
        };

        Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(yamlReader, options);

        // Act
        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, "test input");
        List<WorkflowEvent> events = [];
        await foreach (WorkflowEvent evt in run.WatchStreamAsync())
        {
            events.Add(evt);
        }

        // Assert — executor ran
        Assert.True(capture.Invoked);
        Assert.Contains(events.OfType<ExecutorInvokedEvent>(), e => e.ExecutorId == "run_biz");
        Assert.Contains(events.OfType<ExecutorCompletedEvent>(), e => e.ExecutorId == "run_biz");

        // Assert — YAML scalar config was read
        Assert.Equal("OrderFulfillment", capture.ProcessName);
        Assert.True(capture.RetryOnFailure);
        Assert.Equal(30, capture.Timeout);

        // Assert — nested YAML config was read
        Assert.Equal("us-east", capture.Region);
        Assert.Equal("high", capture.Priority);

        // Assert — output variable was set and used by SendActivity
        Assert.Contains(events.OfType<MessageActivityEvent>(), e => e.Message.Contains("OrderFulfillment:us-east:high"));
    }

    [Fact]
    public void UnknownKindPreservesAllYamlPropertiesInRawData()
    {
        // Arrange
        using StreamReader yamlReader = File.OpenText(Path.Combine("Workflows", "CustomAction.yaml"));
        var rootElement = Microsoft.Agents.ObjectModel.Yaml.YamlSerializer.Deserialize<BotElement>(yamlReader);
        var dialog = (AdaptiveDialog)rootElement!;

        // Act
        var unknownAction = dialog.BeginDialog!.Actions.OfType<UnknownDialogAction>().FirstOrDefault();

        // Assert — basic identity
        Assert.NotNull(unknownAction);
        var raw = Assert.IsAssignableFrom<RecordDataValue>(unknownAction.RawData);
        Assert.Equal("RunBusinessProcess", ((StringDataValue)raw.Properties["kind"]).Value);
        Assert.Equal("run_biz", ((StringDataValue)raw.Properties["id"]).Value);

        // Assert — scalar config properties
        Assert.Equal("OrderFulfillment", ((StringDataValue)raw.Properties["processName"]).Value);
        Assert.True(((BooleanDataValue)raw.Properties["retryOnFailure"]).Value);
        Assert.Equal(30, ((NumberDataValue)raw.Properties["timeout"]).Value);
        Assert.Equal("Local.Result", ((StringDataValue)raw.Properties["output"]).Value);

        // Assert — nested record
        var config = Assert.IsAssignableFrom<RecordDataValue>(raw.Properties["config"]);
        Assert.Equal("us-east", ((StringDataValue)config.Properties["region"]).Value);
        Assert.Equal("high", ((StringDataValue)config.Properties["priority"]).Value);
    }

    [Fact]
    public async Task UnregisteredKind_IsSkippedAsync()
    {
        // Arrange — no handler registered, so RunBusinessProcess should be unsupported
        using StreamReader yamlReader = File.OpenText(Path.Combine("Workflows", "CustomAction.yaml"));
        Mock<ResponseAgentProvider> mockProvider = CreateMockProvider();
        DeclarativeWorkflowOptions options = new(mockProvider.Object)
        {
            LoggerFactory = this.Output,
        };

        Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(yamlReader, options);

        // Act
        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, "test input");
        List<WorkflowEvent> events = [];
        await foreach (WorkflowEvent evt in run.WatchStreamAsync())
        {
            events.Add(evt);
        }

        // Assert — the custom action should NOT appear in events
        Assert.DoesNotContain(events.OfType<DeclarativeActionInvokedEvent>(), e => e.ActionId == "run_biz");
    }

    private static Mock<ResponseAgentProvider> CreateMockProvider()
    {
        Mock<ResponseAgentProvider> mock = new(MockBehavior.Strict);
        mock.Setup(p => p.CreateConversationAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(Guid.NewGuid().ToString("N")));
        mock.Setup(p => p.CreateMessageAsync(It.IsAny<string>(), It.IsAny<ChatMessage>(), It.IsAny<CancellationToken>()))
            .Returns<string, ChatMessage, CancellationToken>((_, msg, _) => Task.FromResult(msg));
        return mock;
    }

    /// <summary>
    /// Captures what the executor read from YAML config at runtime.
    /// </summary>
    private sealed class RunBusinessProcessCapture
    {
        public bool Invoked { get; set; }
        public string? ProcessName { get; set; }
        public bool RetryOnFailure { get; set; }
        public int Timeout { get; set; }
        public string? Region { get; set; }
        public string? Priority { get; set; }
    }

    /// <summary>
    /// Custom executor that reads all its config from YAML RawData properties.
    /// </summary>
    private sealed class RunBusinessProcessExecutor(ActionHandlerContext handlerContext, RunBusinessProcessCapture capture)
        : CustomActionExecutor(handlerContext)
    {
        protected override async ValueTask<object?> ExecuteActionAsync(
            IWorkflowContext context,
            CancellationToken cancellationToken = default)
        {
            var raw = (RecordDataValue)this.RawAction.RawData;

            // Read scalar config
            string processName = ((StringDataValue)raw.Properties["processName"]).Value!;
            bool retry = ((BooleanDataValue)raw.Properties["retryOnFailure"]).Value;
            int timeout = (int)((NumberDataValue)raw.Properties["timeout"]).Value;
            string outputVar = ((StringDataValue)raw.Properties["output"]).Value!;

            // Read nested config
            var config = (RecordDataValue)raw.Properties["config"];
            string region = ((StringDataValue)config.Properties["region"]).Value!;
            string priority = ((StringDataValue)config.Properties["priority"]).Value!;

            // Capture for test assertions
            capture.Invoked = true;
            capture.ProcessName = processName;
            capture.RetryOnFailure = retry;
            capture.Timeout = timeout;
            capture.Region = region;
            capture.Priority = priority;

            // Use config to produce a result and store it in the YAML-specified output variable
            string result = $"{processName}:{region}:{priority}";
            await this.SetVariableAsync(outputVar, result, context).ConfigureAwait(false);

            return null;
        }
    }

    private sealed class RunBusinessProcessHandler(RunBusinessProcessCapture capture) : ICustomActionHandler
    {
        public CustomActionExecutor Create(ActionHandlerContext context) => new RunBusinessProcessExecutor(context, capture);
    }
}
