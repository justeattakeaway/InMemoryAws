// Translated from behavioral/dynamodb/check_ddb_ltr_duplicate_table_name_in_one_region_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-duplicate-table-name-in-one-region-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrDuplicateTableNameInOneRegionRejected
{
    private const string Check = "ddb-ltr-duplicate-table-name-in-one-region-rejected";

    /// <summary>
    /// Table names are unique per account PER REGION: a same-region CreateTable reusing an ACTIVE
    /// name is refused with ResourceInUseException and changes nothing, while the identical request
    /// in another region is accepted and gets its own TableId.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-duplicate-table-name-in-one-region-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var here = ctx.Dynamo;
        var there = ctx.DynamoClient(OtherRegion(ctx));
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-dup-");
        await Create(ctx, here, Check, name, provisioned: true);
        var before = await Active(here, name);

        var got = await Error(() => here.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
        }));
        var want = ("ResourceInUseException", $"Table already exists: {name}");
        Ensure(got == want, $"a second CreateTable for {Py.Repr(name)} in {ctx.Region} raised {Py.Repr(got)}, expected {Py.Repr(want)}");
        var after = (await here.DescribeTableAsync(name)).Table;
        Ensure(
            after.TableId == before.TableId,
            $"the refused create replaced the table: TableId {Py.Repr(before.TableId)} -> {Py.Repr(after.TableId)}");
        Ensure(
            after.BillingModeSummary is null && after.ProvisionedThroughput.ReadCapacityUnits == 5,
            $"the refused PAY_PER_REQUEST create changed billing: {Py.Repr(after.BillingModeSummary?.BillingMode?.Value)} / " +
            $"{Py.Repr(after.ProvisionedThroughput.ReadCapacityUnits)}");

        var resp = await Create(ctx, there, Check, name);
        Ensure(resp.TableDescription.TableName == name, $"the other-region create answered {Py.Repr(resp.TableDescription.TableName)}");
        var other = await Active(there, name);
        Ensure(
            other.TableId != before.TableId,
            $"the {OtherRegion(ctx)} table shares TableId {Py.Repr(other.TableId)} with the {ctx.Region} one");
    }
}
