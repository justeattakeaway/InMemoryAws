// Translated from behavioral/dynamodb/check_ddb_rbp_never_created_table_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-never-created-table-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpNeverCreatedTableArnRejected
{
    private const string Check = "ddb-rbp-never-created-table-arn-rejected";

    /// <summary>
    /// Get and put on a well-formed ARN of a table that does not exist answer ResourceNotFoundException.
    /// Distinct from PolicyNotFoundException, which is the answer for a table that exists without a
    /// policy: a caller deriving "which tables have a policy" must be able to tell the two apart.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-never-created-table-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var real = await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-nx-"));
        var ghost = real.TableArn + "-never-created";

        var (policyCode, policyMessage) = await Refusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = real.TableArn }));
        var expectedPolicyMessage = $"Resource-based policy not found for the provided ResourceArn: {real.TableArn}";
        Ensure(
            policyCode == "PolicyNotFoundException",
            $"control: the existing policy-less table answered {Py.Repr(policyCode)}, expected PolicyNotFoundException");
        Ensure(
            policyMessage == expectedPolicyMessage,
            $"control: expected message {Py.Repr(expectedPolicyMessage)}, got {Py.Repr(policyMessage)}");

        var ghostName = ghost[(ghost.LastIndexOf('/') + 1)..];
        var expectedNotFoundMessage = $"Requested resource not found: Table: {ghostName} not found";

        var (gotCode, gotMessage) = await Refusal(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = ghost }));
        Ensure(
            gotCode == "ResourceNotFoundException",
            $"GetResourcePolicy on a never-created table answered {Py.Repr(gotCode)}, expected ResourceNotFoundException");
        Ensure(
            gotMessage == expectedNotFoundMessage,
            $"GetResourcePolicy: expected message {Py.Repr(expectedNotFoundMessage)}, got {Py.Repr(gotMessage)}");

        var (putCode, putMessage) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = ghost,
            Policy = Dumps(Doc(ctx, ghost, ["dynamodb:GetItem"])),
        }));
        Ensure(
            putCode == "ResourceNotFoundException",
            $"PutResourcePolicy on a never-created table answered {Py.Repr(putCode)}, expected ResourceNotFoundException");
        Ensure(
            putMessage == expectedNotFoundMessage,
            $"PutResourcePolicy: expected message {Py.Repr(expectedNotFoundMessage)}, got {Py.Repr(putMessage)}");

        var names = new List<string>();
        string? start = null;
        do
        {
            var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
            names.AddRange((page.TableNames ?? []).Where(n => n == ghostName));
            start = page.LastEvaluatedTableName;
        }
        while (!string.IsNullOrEmpty(start));
        Ensure(names.Count == 0, $"the refused put created the table: {Py.Repr(names)}");
    }
}
