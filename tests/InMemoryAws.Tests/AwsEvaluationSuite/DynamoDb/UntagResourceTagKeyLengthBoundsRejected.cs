// Translated from behavioral/dynamodb/check_untag_resource_tag_key_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.untag-resource-tag-key-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntagResourceTagKeyLengthBoundsRejected
{
    private const string Check = "untag-resource-tag-key-length-bounds-rejected";
    private const string ShortKey = "q";
    private static readonly string LongKey = new('L', 128);

    private static async Task<HashSet<string>> TagKeys(IAmazonDynamoDB ddb, string arn) =>
        [.. (await ListTagsOfResourceArnLengthBoundsRejected.TagMap(ddb, arn)).Keys];

    /// <summary>Poll ListTagsOfResource until it reports exactly <paramref name="want"/>; tagging converges lazily.</summary>
    private static async Task AwaitKeys(IAmazonDynamoDB ddb, string arn, HashSet<string> want, double budgetSeconds = 90.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var seen = await TagKeys(ddb, arn);
            if (seen.SetEquals(want))
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"tag keys settled on {Py.Repr(DynamoDbItemChecks.Sorted(seen))}, expected {Py.Repr(DynamoDbItemChecks.Sorted(want))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// UntagResource with an empty tag key or a 129-character key is refused with
    /// ValidationException and removes nothing; untagging 1- and 128-character keys succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.untag-resource-tag-key-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var raw = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-untag-");
        var arn = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new("doc", KeyType.HASH)],
            AttributeDefinitions = [new("doc", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags =
            [
                new Tag { Key = "sim2real", Value = Check },
                new Tag { Key = ShortKey, Value = "short" },
                new Tag { Key = LongKey, Value = "long" },
            ],
        })).TableDescription.TableArn;
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        HashSet<string> every = ["sim2real", ShortKey, LongKey];
        await AwaitKeys(ddb, arn, every);

        var empty = await DynamoDbTableChecks.RefusalOf(
            () => raw.UntagResourceAsync(new UntagResourceRequest { ResourceArn = arn, TagKeys = [string.Empty] }),
            answer => $"the request was accepted instead of refused: {answer}");
        (string?, string?) wantEmpty = ("ValidationException", "The Tag Key provided is invalid, Key: ");
        Ensure(empty == wantEmpty, $"untagging an empty key answered {Py.Repr(empty)}, expected {Py.Repr(wantEmpty)}");

        var over = new string('L', 129);
        var tooLong = await DynamoDbTableChecks.RefusalOf(
            () => raw.UntagResourceAsync(new UntagResourceRequest { ResourceArn = arn, TagKeys = [over] }),
            answer => $"the request was accepted instead of refused: {answer}");
        (string?, string?) wantLong = ("ValidationException", $"The Tag Key provided is invalid, Key: {over}");
        Ensure(tooLong == wantLong, $"untagging a 129-char key answered {Py.Repr(tooLong)}, expected {Py.Repr(wantLong)}");

        var afterRefusals = await TagKeys(ddb, arn);
        Ensure(afterRefusals.SetEquals(every), $"the refused untags changed the tag keys to {Py.Repr(DynamoDbItemChecks.Sorted(afterRefusals))}");

        await ddb.UntagResourceAsync(new UntagResourceRequest { ResourceArn = arn, TagKeys = [ShortKey, LongKey] });
        await AwaitKeys(ddb, arn, ["sim2real"]);
    }
}
