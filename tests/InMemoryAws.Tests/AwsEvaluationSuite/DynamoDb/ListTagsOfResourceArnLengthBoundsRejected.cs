// Translated from behavioral/dynamodb/check_list_tags_of_resource_arn_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-tags-of-resource-arn-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListTagsOfResourceArnLengthBoundsRejected
{
    private const string Check = "list-tags-of-resource-arn-length-bounds-rejected";

    /// <summary>Delete the table once it is settled and wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>
    /// ListTagsOfResource refuses an empty ResourceArn and one padded to 1283 or 1284 characters
    /// with a ValidationException, while the table's own ARN lists the tags it was created with.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-tags-of-resource-arn-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-tagarn-");
        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "colour", Value = "teal" }],
        })).TableDescription;
        ctx.OnCleanup(async () =>
        {
            try
            {
                await DropTable(ddb, table);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var arn = created.TableArn;
        Ensure(arn == $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}",
            $"CreateTable returned a TableArn of {arn.Length} characters not of the table form");

        // At and past the 1283-character bound the ARN-form rule answers, naming the value sent.
        foreach (var size in new[] { 1283, 1284 })
        {
            var padded = arn + "/" + new string('x', size - 1 - arn.Length);
            Ensure(padded.Length == size, $"the padded ARN is {padded.Length} characters, expected {size}");
            var got = await DynamoDbTableChecks.RefusalOf(
                () => ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = padded }),
                answer => $"the call was accepted but should have been refused: {answer}");
            (string?, string?) wantPadded = (
                "ValidationException",
                "One or more parameter values were invalid: Provided Arn is not a DynamoDB resource "
                + $"arn: {padded}");
            Ensure(got == wantPadded, $"a {size}-character ResourceArn answered {Py.Repr(got.Code)} with a {got.Message?.Length ?? 0}-character message");
        }

        var empty = await DynamoDbTableChecks.RefusalOf(
            () => unchecked_.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = string.Empty }),
            answer => $"the call was accepted but should have been refused: {answer}");
        (string?, string?) wantEmpty = (
            "ValidationException",
            "One or more parameter values were invalid: ARNs must start with 'arn:': ");
        Ensure(empty == wantEmpty, $"an empty ResourceArn answered {Py.Repr(empty)}");

        // Positive control: the same read naming the table's own ARN.
        var want = new Dictionary<string, string> { ["sim2real"] = Check, ["colour"] = "teal" };
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(90);
        var listed = await TagMap(ddb, arn);
        while (!Py.Equal(listed, want))
        {
            Ensure(FidelityTime.UtcNow < deadline, $"the table's tags never read back as {Py.Repr(want)}: {Py.Repr(listed)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            listed = await TagMap(ddb, arn);
        }
    }

    /// <summary>Every tag ListTagsOfResource reports for <paramref name="arn"/>, following NextToken.</summary>
    internal static async Task<Dictionary<string, string>> TagMap(IAmazonDynamoDB ddb, string arn)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        string? token = null;
        while (true)
        {
            var page = await ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = arn, NextToken = token });
            foreach (var tag in page.Tags ?? [])
            {
                found[tag.Key] = tag.Value;
            }

            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return found;
            }
        }
    }
}
