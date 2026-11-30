// Translated from behavioral/dynamodb/check_vvd_pk_sk_on_demand_table_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-pk-sk-on-demand-table-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdPkSkOnDemandTableRoundTrip
{
    private const string Check = "vvd-pk-sk-on-demand-table-round-trip";

    private static async Task<Dictionary<string, string>> Tags(IAmazonDynamoDB ddb, string arn) =>
        ((await ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = arn })).Tags ?? [])
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);

    /// <summary>Poll ListTagsOfResource until <paramref name="predicate"/>(tags) holds; raises on timeout.</summary>
    private static async Task<Dictionary<string, string>> PollTags(
        IAmazonDynamoDB ddb, string arn, Func<Dictionary<string, string>, bool> predicate, double timeoutSeconds = 30.0, double intervalSeconds = 1.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
        var last = new Dictionary<string, string>();
        while (FidelityTime.UtcNow < deadline)
        {
            last = await Tags(ddb, arn);
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }

        throw Fail($"tags never matched the expected condition within {timeoutSeconds:0.0}s: {Py.Repr(last)}");
    }

    /// <summary>
    /// CreateTable's own Tags round-trip through ListTagsOfResource verbatim with no
    /// TagResource call, and interleave correctly with later TagResource/UntagResource calls
    /// on a composite-key on-demand table rather than being replaced or protected by them.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-pk-sk-on-demand-table-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-tbl-");
        var created = new Dictionary<string, string> { ["sim2real"] = Check, ["owner"] = FidelityContext.UniqueName("team-") };
        var t = await VvdTables.PkSkTable(ctx, ddb, name, created.Select(kv => (kv.Key, kv.Value)));
        var arn = t.TableArn;

        var got = await Tags(ddb, arn);
        Ensure(Py.Equal(got, created),
            $"ListTagsOfResource read back {Py.Repr(got)} right after CreateTable; expected the CreateTable "
            + $"Tags {Py.Repr(created)} verbatim, with no TagResource call made");

        await ddb.TagResourceAsync(new TagResourceRequest { ResourceArn = arn, Tags = [new Tag { Key = "stage", Value = "created" }] });
        var withExtra = await PollTags(ddb, arn, d => d.ContainsKey("stage"));
        var expected = new Dictionary<string, string>(created) { ["stage"] = "created" };
        Ensure(Py.Equal(withExtra, expected),
            $"TagResource after creation gave {Py.Repr(withExtra)}; expected it to ADD to the CreateTable "
            + $"tags {Py.Repr(created)}, giving {Py.Repr(expected)}, not replace them");

        await ddb.UntagResourceAsync(new UntagResourceRequest { ResourceArn = arn, TagKeys = ["owner"] });
        var afterUntag = await PollTags(ddb, arn, d => !d.ContainsKey("owner"));
        expected = new Dictionary<string, string> { ["sim2real"] = Check, ["stage"] = "created" };
        Ensure(Py.Equal(afterUntag, expected),
            $"UntagResource(['owner']) on a tag set at CreateTable gave {Py.Repr(afterUntag)}; expected "
            + $"{Py.Repr(expected)} -- a creation-time tag is removable like any other");
    }
}
