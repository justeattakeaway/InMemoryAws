// Translated from behavioral/dynamodb/check_update_ttl_empty_attribute_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-ttl-empty-attribute-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTtlEmptyAttributeNameRejected
{
    private const string Check = "update-ttl-empty-attribute-name-rejected";
    private const double EnableBudgetSeconds = 300.0;

    private static Dictionary<string, object?> Described(TimeToLiveDescription d)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (d.TimeToLiveStatus is not null)
        {
            dict["TimeToLiveStatus"] = d.TimeToLiveStatus.Value;
        }

        if (d.AttributeName is not null)
        {
            dict["AttributeName"] = d.AttributeName;
        }

        return dict;
    }

    /// <summary>
    /// UpdateTimeToLive refuses an empty TTL AttributeName by the model's minimum length and leaves
    /// TTL DISABLED, while a one-character name is accepted and reported back once TTL is ENABLED.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-ttl-empty-attribute-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ttlmin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var got = await DynamoDbTableChecks.RefusalOf(
            () => unchecked_.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest
            {
                TableName = table,
                TimeToLiveSpecification = new TimeToLiveSpecification { Enabled = true, AttributeName = string.Empty },
            }),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value '' at 'timeToLiveSpecification.attributeName' "
            + "failed to satisfy constraint: Member must have length greater than or equal to 1");
        Ensure(got == want, $"an empty TTL AttributeName: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var untouched = Described((await ddb.DescribeTimeToLiveAsync(new DescribeTimeToLiveRequest { TableName = table })).TimeToLiveDescription);
        Ensure(Py.Equal(untouched, new Dictionary<string, object?> { ["TimeToLiveStatus"] = "DISABLED" }),
            $"the refused UpdateTimeToLive changed the TTL description: {Py.Repr(untouched)}");

        var answer = (await ddb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest
        {
            TableName = table,
            TimeToLiveSpecification = new TimeToLiveSpecification { Enabled = true, AttributeName = "e" },
        })).TimeToLiveSpecification;
        Ensure(answer is { Enabled: true, AttributeName: "e" },
            $"UpdateTimeToLive with a one-character name answered {Py.Repr((answer?.Enabled, answer?.AttributeName))}");

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(EnableBudgetSeconds);
        Dictionary<string, object?> described;
        while (true)
        {
            described = Described((await ddb.DescribeTimeToLiveAsync(new DescribeTimeToLiveRequest { TableName = table })).TimeToLiveDescription);
            if (described.TryGetValue("TimeToLiveStatus", out var status) && (string?)status == "ENABLED")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"TTL on 'e' did not reach ENABLED in {EnableBudgetSeconds:0.0}s: {Py.Repr(described)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
        }

        Ensure(Py.Equal(described, new Dictionary<string, object?> { ["TimeToLiveStatus"] = "ENABLED", ["AttributeName"] = "e" }),
            $"DescribeTimeToLive reported {Py.Repr(described)}, expected ENABLED on the one-character name 'e'");
    }
}
