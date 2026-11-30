// Translated from behavioral/dynamodb/check_ddb_wf_table_name_differing_only_in_case_is_a_separate_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-table-name-differing-only-in-case-is-a-separate-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfTableNameDifferingOnlyInCaseIsASeparateTable
{
    private const string Check = "ddb-wf-table-name-differing-only-in-case-is-a-separate-table";

    /// <summary>
    /// Table names are case-sensitive: a name differing only in case creates a separate, empty table.
    /// The seeded table keeps its items, an unused case variant is not found, and only the exact name conflicts.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-table-name-differing-only-in-case-is-a-separate-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var baseName = FidelityContext.UniqueName("sim2real-ddbwf-case-");
        var (lower, upper, unused) = ($"{baseName}-estate", $"{baseName}-ESTATE", $"{baseName}-Estate");

        CreateTableRequest Schema(string table)
        {
            var request = TableRequest();
            request.TableName = table;
            request.Tags = [new Tag { Key = "sim2real", Value = Check }];
            return request;
        }

        async Task Create(string table)
        {
            await ddb.CreateTableAsync(Schema(table));
            // A failed delete raises, except the table's not-found.
            ctx.OnCleanup(async () =>
            {
                var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
                if (error is not null && error.Code != "ResourceNotFoundException")
                {
                    throw error.Exception;
                }
            });
            await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 250);
        }

        await Create(lower);
        await PutAll(ddb, lower);
        var before = await ReadAll(ddb, lower);
        Ensure(before.Count == Rows.Count, $"the seeded table holds {before.Count} items, expected {Rows.Count}");
        var lowerId = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = lower })).Table.TableId;

        // A case variant that was never created does not resolve to the existing table.
        var got = await Error(() => ddb.DescribeTableAsync(new DescribeTableRequest { TableName = unused }));
        Ensure(
            got == ("ResourceNotFoundException", $"Requested resource not found: Table: {unused} not found"),
            $"DescribeTable on the never-created case variant gave {ErrorRepr(got)}");

        // The upper-case variant is a distinct name, so CreateTable succeeds.
        await Create(upper);
        var upperDesc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = upper })).Table;
        Ensure(upperDesc.TableName == upper, $"the new table reports name {Py.Repr(upperDesc.TableName)}, expected {Py.Repr(upper)}");
        Ensure(upperDesc.TableId != lowerId, "the case-variant table shares the seeded table's TableId; it must be a separate table");
        var upperState = await ReadAll(ddb, upper);
        Ensure(upperState.Count == 0, $"the case-variant table holds {StateRepr(upperState)}; a new table must be empty");
        var after = await ReadAll(ddb, lower);
        Ensure(SameState(after, before), $"the seeded table reads {StateRepr(after)} after the case-variant create, expected {StateRepr(before)}");

        // The conflict is on the exact name: re-creating the upper-case table is refused.
        got = await Error(() => ddb.CreateTableAsync(Schema(upper)));
        Ensure(
            got == ("ResourceInUseException", $"Table already exists: {upper}"),
            $"re-creating the exact upper-case name gave {ErrorRepr(got)}");
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = upper,
            Item = Item(("id", S("web-009")), ("timestamp", S("t")), ("workflowId", S("wf-gamma")), ("status", S("new"))),
        });
        Ensure(SameState(await ReadAll(ddb, lower), before), "a write to the case-variant table changed the seeded table's contents");
        upperState = await ReadAll(ddb, upper);
        Ensure(
            upperState.Keys.SequenceEqual([("web-009", "t")]),
            $"the case-variant table holds {StateRepr(upperState)}, expected only its own write");
    }
}
