// Translated from behavioral/dynamodb/check_ddb_wf_ttl_enable_accepts_key_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-ttl-enable-accepts-key-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfTtlEnableAcceptsKeyAttribute
{
    private const string Check = "ddb-wf-ttl-enable-accepts-key-attribute";

    /// <summary>
    /// A fresh table reports TTL DISABLED with no AttributeName at all, then UpdateTimeToLive
    /// accepts naming the table's own range key as the TTL attribute and converges to ENABLED on
    /// it, though that key is a String, not a Number.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-ttl-enable-accepts-key-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await SeededTable.Create(ctx, Check, "sim2real-ddbwf-ttl-", TableRequest(), maxAttempts: 60);

        static string TtlRepr(TimeToLiveDescription d) =>
            "{" + string.Join(", ", new[]
            {
                d.TimeToLiveStatus is null ? null : $"'TimeToLiveStatus': {Py.Repr(d.TimeToLiveStatus.Value)}",
                d.AttributeName is null ? null : $"'AttributeName': {Py.Repr(d.AttributeName)}",
            }.Where(s => s is not null)) + "}";

        var before = (await ddb.DescribeTimeToLiveAsync(new DescribeTimeToLiveRequest { TableName = name })).TimeToLiveDescription;
        Ensure(
            before.TimeToLiveStatus == TimeToLiveStatus.DISABLED,
            $"TimeToLiveStatus is {Py.Repr(before.TimeToLiveStatus?.Value)} on a table that never enabled " +
            $"TTL, expected 'DISABLED'; the whole description was {TtlRepr(before)}");
        Ensure(
            before.AttributeName is null,
            $"DescribeTimeToLive named AttributeName {Py.Repr(before.AttributeName)} on a table with " +
            "TTL disabled; with no TTL there is no attribute and the key must be absent");

        var enabled = (await ddb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest
        {
            TableName = name,
            TimeToLiveSpecification = new TimeToLiveSpecification { Enabled = true, AttributeName = "timestamp" },
        })).TimeToLiveSpecification;
        Ensure(
            enabled is { Enabled: true, AttributeName: "timestamp" },
            "UpdateTimeToLive must accept the range key 'timestamp' as the TTL attribute and echo " +
            $"it back even though it is a String key attribute, not a Number; got {{'Enabled': {Py.Repr(enabled?.Enabled)}, 'AttributeName': {Py.Repr(enabled?.AttributeName)}}}");

        var live = await Poll(
            async () => (await ddb.DescribeTimeToLiveAsync(new DescribeTimeToLiveRequest { TableName = name })).TimeToLiveDescription,
            ttl => ttl.TimeToLiveStatus == TimeToLiveStatus.ENABLED,
            timeoutSeconds: 120,
            intervalSeconds: 3.0,
            failure: last => $"TTL on {name} reaching ENABLED on the range key not met within 120s. Last result: {TtlRepr(last)}");
        Ensure(
            live.TimeToLiveStatus == TimeToLiveStatus.ENABLED && live.AttributeName == "timestamp",
            $"TTL must converge to ENABLED naming the range key 'timestamp'; got {TtlRepr(live)}");
    }
}
