// Translated from behavioral/dynamodb/check_ddb_ltr_protected_table_delete_rejected_while_its_same_named_twin_in_another_region_deletes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-protected-table-delete-rejected-while-its-same-named-twin-in-another-region-deletes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrProtectedTableDeleteRejectedWhileItsSameNamedTwinInAnotherRegionDeletes
{
    private const string Check = "ddb-ltr-protected-table-delete-rejected-while-its-same-named-twin-in-another-region-deletes";

    private const string Protected =
        "Resource cannot be deleted as it is currently protected against deletion. Disable deletion protection first.";

    /// <summary>
    /// Deletion protection set on one region's table refuses its DeleteTable while the same-named table in another region deletes, and clearing the flag lets the protected one go.
    /// Table settings belong to the regional table, not to the name, so a guard in one region neither leaks to nor is lost through the other.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-protected-table-delete-rejected-while-its-same-named-twin-in-another-region-deletes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (first, second) = (ctx.Region, OtherRegion(ctx));
        var here = ctx.DynamoClient(first);
        var there = ctx.DynamoClient(second);
        var clients = new Dictionary<string, IAmazonDynamoDB> { [first] = here, [second] = there };
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-guard-");
        foreach (var r in new[] { first, second })
        {
            await Create(ctx, clients[r], Check, name);
        }

        foreach (var r in new[] { first, second })
        {
            await Active(clients[r], name);
        }

        await here.UpdateTableAsync(new UpdateTableRequest { TableName = name, DeletionProtectionEnabled = true });
        await Poll(
            async () => (await here.DescribeTableAsync(name)).Table,
            t => t.DeletionProtectionEnabled == true,
            description: $"deletion protection on the {first} copy enabled");
        var other = (await there.DescribeTableAsync(name)).Table;
        Ensure(
            other.DeletionProtectionEnabled == false,
            $"protecting the {first} copy changed the {second} copy to {Py.Repr(other.DeletionProtectionEnabled)}");

        var got = await Error(() => here.DeleteTableAsync(name));
        var protectedError = ("ValidationException", Protected);
        Ensure(
            got == protectedError,
            $"DeleteTable on the protected {first} copy answered {Py.Repr(got)}, expected {Py.Repr(protectedError)}");

        await there.DeleteTableAsync(name);
        await there.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
        var code = (await Error(() => there.DescribeTableAsync(name))).Code;
        Ensure(code == "ResourceNotFoundException", $"the deleted {second} copy describes as {Py.Repr(code)}");
        var kept = (await here.DescribeTableAsync(name)).Table;
        Ensure(
            kept.TableStatus == TableStatus.ACTIVE && kept.DeletionProtectionEnabled == true,
            $"after the {second} delete the {first} copy is {Py.Repr(kept.TableStatus?.Value)} with protection " +
            $"{Py.Repr(kept.DeletionProtectionEnabled)}, expected ACTIVE and protected");

        await here.UpdateTableAsync(new UpdateTableRequest { TableName = name, DeletionProtectionEnabled = false });
        await Poll(
            async () => (await here.DescribeTableAsync(name)).Table,
            t => t.DeletionProtectionEnabled == false,
            description: $"deletion protection on the {first} copy cleared");
        await here.DeleteTableAsync(name);
        await here.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
        code = (await Error(() => here.DescribeTableAsync(name))).Code;
        Ensure(code == "ResourceNotFoundException", $"after clearing protection the deleted {first} copy describes as {Py.Repr(code)}");
    }
}
