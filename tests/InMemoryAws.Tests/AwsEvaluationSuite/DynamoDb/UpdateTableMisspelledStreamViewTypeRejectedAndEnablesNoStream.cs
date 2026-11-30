// Translated from behavioral/dynamodb/check_update_table_misspelled_stream_view_type_rejected_and_enables_no_stream.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-misspelled-stream-view-type-rejected-and-enables-no-stream</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableMisspelledStreamViewTypeRejectedAndEnablesNoStream
{
    private const string Check = "update-table-misspelled-stream-view-type-rejected-and-enables-no-stream";

    // A table update settles to ACTIVE within this deadline.
    private const double ActiveDeadlineSeconds = 180;

    /// <summary>DescribeTable polled until the table is ACTIVE; raises at the deadline.</summary>
    private static async Task<TableDescription> WaitActive(IAmazonDynamoDB ddb, string name)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(ActiveDeadlineSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(name)).Table;
            if (desc.TableStatus?.Value == "ACTIVE")
            {
                return desc;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table stuck in {Py.Repr(desc.TableStatus)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Enabling a stream with an unknown StreamViewType is a ValidationException naming the valid set, and no stream is created.
    /// The corrected view type then enables the stream, so the refusal is pinned to the one bad value.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-misspelled-stream-view-type-rejected-and-enables-no-stream")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var name = FidelityContext.UniqueName("sim2real-ddbview-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name));
        await WaitActive(ddb, name);

        var got = await TableInventory.Error(() => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = "NEW_AND_OLD_IMAGE" },
        }));
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'NEW_AND_OLD_IMAGE' at "
            + "'streamSpecification.streamViewType' failed to satisfy constraint: Member must "
            + "satisfy enum value set: [OLD_IMAGE, KEYS_ONLY, NEW_AND_OLD_IMAGES, NEW_IMAGE]"),
            $"enabling a stream with the misspelled view type gave {Py.Repr(got)}");

        var desc = (await ddb.DescribeTableAsync(name)).Table;
        Ensure(desc.StreamSpecification is null && desc.LatestStreamArn is null,
            $"the refused update left StreamSpecification {Py.Repr(desc.StreamSpecification?.StreamViewType)} and "
            + $"LatestStreamArn present={(desc.LatestStreamArn is not null ? "True" : "False")}; no stream may exist");
        var listed = (await streams.ListStreamsAsync(new Amazon.DynamoDBStreams.Model.ListStreamsRequest { TableName = name })).Streams ?? [];
        Ensure(listed.Count == 0, $"ListStreams for the table reports {listed.Count} stream(s) after the refusal");

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
        });
        desc = await WaitActive(ddb, name);
        Ensure(desc.StreamSpecification is { StreamEnabled: true } && desc.StreamSpecification.StreamViewType?.Value == "NEW_AND_OLD_IMAGES",
            $"the corrected update left StreamSpecification {Py.Repr((desc.StreamSpecification?.StreamEnabled, desc.StreamSpecification?.StreamViewType?.Value))}");
        var arn = desc.LatestStreamArn;
        var arns = ((await streams.ListStreamsAsync(new Amazon.DynamoDBStreams.Model.ListStreamsRequest { TableName = name })).Streams ?? [])
            .Select(s => s.StreamArn).ToList();
        Ensure(arns.SequenceEqual([arn]),
            $"ListStreams for the table reports {arns.Count} stream(s), expected exactly the one the "
            + "corrected update created");
        var view = (await streams.DescribeStreamAsync(new Amazon.DynamoDBStreams.Model.DescribeStreamRequest { StreamArn = arn })).StreamDescription.StreamViewType?.Value;
        Ensure(view == "NEW_AND_OLD_IMAGES", $"DescribeStream reports view type {Py.Repr(view)}");
    }
}
