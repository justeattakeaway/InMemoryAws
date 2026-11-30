// Translated from behavioral/events/check_create_event_bus_log_config_include_detail_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.create-event-bus-log-config-include-detail-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateEventBusLogConfigIncludeDetailOutsideEnumRejected
{
    private const string Check = "create-event-bus-log-config-include-detail-outside-enum-rejected";

    /// <summary>
    /// CreateEventBus refuses a LogConfig.IncludeDetail outside NONE and FULL and creates no bus;
    /// the same name with FULL then creates a bus whose LogConfig reads back as sent.
    /// </summary>
    [Test]
    [DisplayName("events.create-event-bus-log-config-include-detail-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-detail-bus-");

        // Registered first: a target that wrongly accepts the refused create still gets its bus removed.
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        var (code, message) = await Refusal(() => events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = name,
            LogConfig = new LogConfig { IncludeDetail = "PARTIAL", Level = "ERROR" },
            Tags = Tags(Check),
        }));
        const string expected =
            "1 validation error detected: Value 'PARTIAL' at 'logConfig.includeDetail' failed to " +
            "satisfy constraint: Member must satisfy enum value set: [FULL, NONE]";
        Ensure(
            (code, message) == ("ValidationException", expected),
            $"IncludeDetail PARTIAL gave {Repr((code, message))}, expected ValidationException {Repr(expected)}");

        var missing = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name }));
        Ensure(missing == ("ResourceNotFoundException", $"Event bus {name} does not exist."), $"describing the refused bus gave {Repr(missing)}");

        var created = await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = name,
            LogConfig = new LogConfig { IncludeDetail = "FULL", Level = "ERROR" },
            Tags = Tags(Check),
        });
        Ensure(
            created.EventBusArn == $"arn:aws:events:{ctx.Region}:{ctx.Account}:event-bus/{name}",
            "the legal create returned an ARN that is not this bus in this account and region");
        var described = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name });
        Ensure(described.Name == name, $"DescribeEventBus named {Repr(described.Name)}");
        var logConfig = described.LogConfig is null
            ? null
            : new Dictionary<string, object?> { ["IncludeDetail"] = described.LogConfig.IncludeDetail?.Value, ["Level"] = described.LogConfig.Level?.Value };
        Ensure(
            described.LogConfig is { } stored && stored.IncludeDetail == "FULL" && stored.Level == "ERROR",
            $"the stored LogConfig is {Repr(logConfig)}, expected FULL at ERROR");
    }
}
