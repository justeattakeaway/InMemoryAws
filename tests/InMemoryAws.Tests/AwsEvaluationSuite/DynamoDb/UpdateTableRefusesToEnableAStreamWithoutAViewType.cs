// Translated from behavioral/dynamodb/check_update_table_refuses_to_enable_a_stream_without_a_view_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-refuses-to-enable-a-stream-without-a-view-type</summary>
/// <remarks>
/// The Python file carries a whole stack's scaffolding (IAM roles, Lambda functions, queues, log
/// groups); this check uses only its table helpers, <c>_table</c>, <c>_wait_table</c> and <c>_error</c>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableRefusesToEnableAStreamWithoutAViewType
{
    private const string Prefix = "sim2real-onyx-";

    // A fresh role, function and mapping converge within a minute; the tail is the deadline.
    private const double PropagationDeadlineSeconds = 150;

    /// <summary>The stack's PAY_PER_REQUEST table keyed by <c>id</c>, with no stream.</summary>
    private static async Task<string> Table(FidelityContext ctx, IAmazonDynamoDB ddb, string kind)
    {
        var name = FidelityContext.UniqueName($"{Prefix}{kind}-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("id", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            Tags =
            [
                new Tag { Key = "sim2real:managed", Value = "true" },
                new Tag { Key = "sim2real:prefix", Value = "sim2real-onyx" },
            ],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name));
        await WaitTable(ddb, name);
        return name;
    }

    private static async Task<TableDescription> WaitTable(IAmazonDynamoDB ddb, string name)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(PropagationDeadlineSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(name)).Table;
            if (desc.TableStatus?.Value == "ACTIVE")
            {
                return desc;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table {name} stuck in {Py.Repr(desc.TableStatus)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Enabling a stream with no StreamViewType is a ValidationException that leaves the table without
    /// a LatestStreamArn; the same call naming NEW_AND_OLD_IMAGES enables the stream.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-refuses-to-enable-a-stream-without-a-view-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var t = await Table(ctx, ddb, "regression");

        var error = await FidelityContext.CaptureError(() => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = t,
            StreamSpecification = new StreamSpecification { StreamEnabled = true },
        })) ?? throw Fail("the call succeeded; real AWS rejects it, so there is no error code");
        var (code, msg) = error.CodeAndMessage();
        Ensure(code == "ValidationException", $"got {Py.Repr(code)}: {msg}");
        const string expected = "One or more parameter values were invalid: "
            + "If stream is being enabled then UpdateViewType is required";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        var desc = await WaitTable(ddb, t);
        Ensure(desc.LatestStreamArn is null, $"a refused update left a stream: {Py.Repr(desc.LatestStreamArn)}");

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = t,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
        });
        desc = await WaitTable(ddb, t);
        Ensure(desc.StreamSpecification is { StreamEnabled: true } && desc.StreamSpecification.StreamViewType?.Value == "NEW_AND_OLD_IMAGES",
            Py.Repr((desc.StreamSpecification?.StreamEnabled, desc.StreamSpecification?.StreamViewType?.Value)));
        Ensure(desc.LatestStreamArn?.StartsWith(desc.TableArn + "/stream/", StringComparison.Ordinal) == true, desc.LatestStreamArn ?? "None");
    }
}
