// Translated from behavioral/dynamodb/check_ddb_rbp_recreated_table_does_not_inherit_the_old_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-recreated-table-does-not-inherit-the-old-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpRecreatedTableDoesNotInheritTheOldPolicy
{
    private const string Check = "ddb-rbp-recreated-table-does-not-inherit-the-old-policy";

    /// <summary>
    /// A table deleted with a policy and re-created under the same name starts with no policy.
    /// The policy belongs to the table, not to the name or the ARN string, which the new table
    /// reuses exactly.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-recreated-table-does-not-inherit-the-old-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-rbp-recr-");
        var arn = (await MakeTable(ctx, Check, name)).TableArn;
        await PutPolicy(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"]));
        await RetryInUse(() => ddb.DeleteTableAsync(name));
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);

        var again = await MakeTable(ctx, Check, name);
        Ensure(again.TableArn == arn, $"the re-created table's ARN is {Py.Repr(again.TableArn)}, expected the reused {Py.Repr(arn)}");
        var (code, message) = await Refusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
        Ensure(
            code == "PolicyNotFoundException",
            $"the re-created table answers {Py.Repr(code)}; it must not inherit the deleted table's policy");
        var expectedMessage = $"Resource-based policy not found for the provided ResourceArn: {arn}";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }
}
