// Translated from behavioral/dynamodb/check_ddb_ltr_delete_and_put_in_the_wrong_region_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-delete-and-put-in-the-wrong-region-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrDeleteAndPutInTheWrongRegionRejected
{
    private const string Check = "ddb-ltr-delete-and-put-in-the-wrong-region-rejected";

    /// <summary>
    /// DeleteTable and PutItem by name in a region without the table are ResourceNotFoundException and leave the table intact.
    /// A delete or write sent to the wrong regional endpoint must never reach the same-named table
    /// elsewhere; the identical delete sent to the table's own region then removes it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-delete-and-put-in-the-wrong-region-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var key = Item(("id", S("probe")));
        var other = OtherRegion(ctx);
        var here = ctx.Dynamo;
        var there = ctx.DynamoClient(other);
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-wrdel-");
        await Create(ctx, there, Check, name);
        await Active(there, name);
        var stored = Item(("id", S("probe")), ("home", S(other)));
        await there.PutItemAsync(name, stored);

        var got = await Error(() => here.DeleteTableAsync(name));
        var want = ("ResourceNotFoundException", $"Requested resource not found: Table: {name} not found");
        Ensure(got == want, $"DeleteTable({Py.Repr(name)}) in {ctx.Region} answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        got = await Error(() => here.PutItemAsync(name, Item(("id", S("probe")), ("home", S(ctx.Region)))));
        want = ("ResourceNotFoundException", "Requested resource not found");
        Ensure(got == want, $"PutItem into {Py.Repr(name)} in {ctx.Region} answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var status = (await there.DescribeTableAsync(name)).Table.TableStatus?.Value;
        Ensure(status == "ACTIVE", $"after the refused delete the {other} table is {Py.Repr(status)}, expected ACTIVE");
        var item = (await there.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
        Ensure(Py.Equal(item, stored), $"the {other} item is {Py.Repr(item)} after the refused put, expected {Py.Repr(stored)}");

        var gone = (await there.DeleteTableAsync(name)).TableDescription.TableName;
        Ensure(gone == name, $"DeleteTable in {other} described {Py.Repr(gone)}, expected {Py.Repr(name)}");
        await there.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
        got = await Error(() => there.DescribeTableAsync(name));
        want = ("ResourceNotFoundException", $"Requested resource not found: Table: {name} not found");
        Ensure(got == want, $"DescribeTable after the delete in {other} answered {Py.Repr(got)}, expected {Py.Repr(want)}");
    }
}
