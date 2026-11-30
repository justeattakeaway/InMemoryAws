// Translated from behavioral/dynamodb/check_create_table_tag_value_over_256_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-tag-value-over-256-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableTagValueOver256CharactersRejected
{
    private const string Check = "create-table-tag-value-over-256-characters-rejected";

    private static CreateTableRequest Spec(string name, List<Tag> tags) => new()
    {
        TableName = name,
        KeySchema = [new("id", KeyType.HASH)],
        AttributeDefinitions = [new("id", ScalarAttributeType.S)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        Tags = tags,
    };

    /// <summary>
    /// CreateTable keeps an empty and a 256-character tag value verbatim and refuses a
    /// 257-character one with ValidationException, creating no table for the refused request.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-tag-value-over-256-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var widest = new string('v', 256);
        var kept = FidelityContext.UniqueName("sim2real-tagval-ok-");
        await ddb.CreateTableAsync(Spec(kept,
        [
            new Tag { Key = "sim2real", Value = Check },
            new Tag { Key = "blank", Value = string.Empty },
            new Tag { Key = "widest", Value = widest },
        ]));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, kept, waitMaxAttempts: 120));
        var arn = (await UntilActive(ddb, kept)).TableArn;

        var stored = new Dictionary<string, string>(StringComparer.Ordinal);
        var want = new Dictionary<string, string>(StringComparer.Ordinal) { ["sim2real"] = Check, ["blank"] = string.Empty, ["widest"] = widest };
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        while (FidelityTime.UtcNow < deadline)
        {
            stored = ((await ddb.ListTagsOfResourceAsync(new ListTagsOfResourceRequest { ResourceArn = arn })).Tags ?? [])
                .ToDictionary(t => t.Key, t => t.Value ?? string.Empty, StringComparer.Ordinal);
            if (Py.Equal(stored, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(Py.Equal(stored, want),
            $"tags read back as {{key: len(value)}} {Py.Repr(stored.ToDictionary(e => e.Key, e => (object?)e.Value.Length))}, "
            + $"expected {Py.Repr(want.ToDictionary(e => e.Key, e => (object?)e.Value.Length))}");

        var refused = FidelityContext.UniqueName("sim2real-tagval-long-");
        var tooLong = new string('v', 257);
        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.CreateTableAsync(Spec(refused, [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "widest", Value = tooLong }])),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        // Registered in case the target accepted the request despite the refusal assertion below.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 120));
        (string?, string?) expected = ("ValidationException", $"The Tag Value provided is invalid, Value: {tooLong}");
        Ensure(got == expected, $"257-character tag value: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(refused);
        var gone = DynamoDbTableChecks.TableNotFound(refused);
        Ensure(absent == gone, $"the refused CreateTable left a table behind: expected {Py.Repr(gone)}, got {Py.Repr(absent)}");
    }

    /// <summary>Poll DescribeTable until the table is ACTIVE; fail with the last status otherwise.</summary>
    private static async Task<TableDescription> UntilActive(IAmazonDynamoDB ddb, string name)
    {
        string? status = null;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        while (FidelityTime.UtcNow < deadline)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            status = table.TableStatus?.Value;
            if (status == "ACTIVE")
            {
                return table;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"table never reached ACTIVE; last status {Py.Repr(status)}");
    }
}
