// Translated from behavioral/dynamodb/check_create_table_unknown_stream_view_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-unknown-stream-view-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableUnknownStreamViewTypeRejected
{
    private const string Check = "create-table-unknown-stream-view-type-rejected";

    private static Task<CreateTableResponse> Create(IAmazonDynamoDB ddb, string name, string view) =>
        ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new("orderId", KeyType.HASH)],
            AttributeDefinitions = [new("orderId", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = view },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

    /// <summary>
    /// CreateTable with a StreamViewType outside NEW_IMAGE, OLD_IMAGE, NEW_AND_OLD_IMAGES and
    /// KEYS_ONLY is refused and leaves no table; the same table with NEW_AND_OLD_IMAGES gets a stream.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-unknown-stream-view-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-svt-");
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 60));
        var got = await DynamoDbTableChecks.RefusalOf(() => Create(ddb, name, "NEW_IMAGES"),
            answer => $"the request was accepted instead of refused: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value 'NEW_IMAGES' at 'streamSpecification.streamViewType' "
            + "failed to satisfy constraint: Member must satisfy enum value set: "
            + "[OLD_IMAGE, KEYS_ONLY, NEW_AND_OLD_IMAGES, NEW_IMAGE]");
        Ensure(got == want, $"a near-miss StreamViewType answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absent = await ddb.DescribeTableRefusal(name);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(name), $"after the refused create DescribeTable answered {Py.Repr(absent)}, expected not-found");

        await Create(ddb, name, "NEW_AND_OLD_IMAGES");
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        TableDescription table;
        while (true)
        {
            table = (await ddb.DescribeTableAsync(name)).Table;
            if (table.TableStatus?.Value == "ACTIVE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table never reached ACTIVE: {Py.Repr(table.TableStatus)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var spec = table.StreamSpecification;
        Ensure(spec is { StreamEnabled: true } && spec.StreamViewType?.Value == "NEW_AND_OLD_IMAGES",
            $"DescribeTable reports StreamSpecification {Py.Repr(spec is null ? null : new Dictionary<string, object?> { ["StreamEnabled"] = spec.StreamEnabled, ["StreamViewType"] = spec.StreamViewType })}");
        var streamArn = table.LatestStreamArn ?? string.Empty;
        var prefix = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{name}/stream/";
        Ensure(streamArn.StartsWith(prefix, StringComparison.Ordinal) && streamArn.Length > prefix.Length,
            $"LatestStreamArn has the wrong shape: {streamArn.Length} chars, "
            + $"prefix match {(streamArn.StartsWith(prefix, StringComparison.Ordinal) ? "True" : "False")}");
    }
}
