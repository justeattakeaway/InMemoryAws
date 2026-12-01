// Translated from behavioral/dynamodb/check_ddb_ltr_deleted_table_reports_deleting_then_leaves_the_inventory.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-deleted-table-reports-deleting-then-leaves-the-inventory</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrDeletedTableReportsDeletingThenLeavesTheInventory
{
    private const string Check = "ddb-ltr-deleted-table-reports-deleting-then-leaves-the-inventory";

    /// <summary>
    /// DeleteTable answers DELETING; the table then leaves ListTables and DescribeTable.
    /// A sibling table stays ACTIVE, so deleting by prefix or wiping the region fails. The transient
    /// listing of a DELETING table is not asserted, since observing it is timing-dependent.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-deleted-table-reports-deleting-then-leaves-the-inventory")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-ddb-ltr-del-");
        var (doomed, keep) = ($"{tok}-doomed", $"{tok}-keep");
        await Create(ctx, ddb, Check, doomed);
        await Create(ctx, ddb, Check, keep);
        await Active(ddb, doomed);
        await Active(ddb, keep);

        var resp = (await ddb.DeleteTableAsync(doomed)).TableDescription;
        Ensure(
            resp.TableName == doomed && resp.TableStatus == TableStatus.DELETING,
            $"DeleteTable answered {Py.Repr(resp.TableName)} / {Py.Repr(resp.TableStatus?.Value)}, expected {Py.Repr(doomed)} / 'DELETING'");
        await ddb.WaitForTableNotExists(doomed, delaySeconds: 2, maxAttempts: 90);

        var (code, msg) = await Error(() => ddb.DescribeTableAsync(doomed));
        Ensure(code == "ResourceNotFoundException", $"DescribeTable on the deleted table raised {Py.Repr(code)}");
        var expected = $"Requested resource not found: Table: {doomed} not found";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        var listed = await Poll(
            async () => (await ListAll(ddb, exclusiveStart: tok)).Where(n => n.StartsWith(tok, StringComparison.Ordinal)).ToList(),
            ns => !ns.Contains(doomed),
            timeoutSeconds: 120.0,
            description: $"{doomed} leaves ListTables");
        Ensure(listed.SequenceEqual([keep]), $"after the delete ListTables shows {Py.Repr(listed)}, expected only [{Py.Repr(keep)}]");
        var status = (await ddb.DescribeTableAsync(keep)).Table.TableStatus?.Value;
        Ensure(status == "ACTIVE", $"the sibling {Py.Repr(keep)} is {Py.Repr(status)} after its neighbour was deleted");
    }
}
