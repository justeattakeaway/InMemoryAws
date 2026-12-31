// Translated from behavioral/dynamodb/check_ddb_rbp_deleted_principal_is_lazily_rewritten_to_its_unique_id_without_revoking_the_grant.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbPolicyEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-deleted-principal-is-lazily-rewritten-to-its-unique-id-without-revoking-the-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDeletedPrincipalIsLazilyRewrittenToItsUniqueIdWithoutRevokingTheGrant
{
    private const string Check = "ddb-rbp-deleted-principal-is-lazily-rewritten-to-its-unique-id-without-revoking-the-grant";

    /// <summary>
    /// Deleting the IAM role a table's resource policy names never revokes the grant: the policy keeps the
    /// SAME RevisionId while its Principal is lazily rewritten from the deleted role's ARN to its opaque
    /// unique id -- the rewrite is a read-time substitution, never a stored mutation.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-deleted-principal-is-lazily-rewritten-to-its-unique-id-without-revoking-the-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var arn = (await MakeTable(ctx, FidelityContext.UniqueName("sim2real-rbp-prn-"), Check)).TableArn;
        var partition = arn.Split(':')[1];
        var roleName = FidelityContext.UniqueName("sim2real-rbp-prn-role-");

        var roleExists = true;
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        var (roleArn, roleId) = (role.Arn, role.RoleId);
        ctx.OnCleanup(() => roleExists ? iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }) : Task.CompletedTask);

        var doc = Doc(ctx, arn, ["dynamodb:GetItem"], principal: roleArn);
        var rev = await PutPolicyNewPrincipal(ddb, arn, doc);
        var served = await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
        Ensure(
            served.RevisionId == rev && Py.Equal(Canon(JsonNode.Parse(served.Policy)), Canon(doc)),
            $"control: while {Py.Repr(roleName)} exists the policy names it by ARN, GET answered {Py.Repr(served.Policy)}");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        roleExists = false;

        var docById = Doc(ctx, arn, ["dynamodb:GetItem"], principal: roleId);

        var rewritten = (await SqsRoleChecks.Poll(
            async () =>
            {
                var (got, _) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
                return got?.Policy.Contains(roleId, StringComparison.Ordinal) == true ? got : null;
            },
            got => got is not null,
            timeoutS: 180))!;
        Ensure(
            rewritten.RevisionId == rev,
            "the lazy Principal rewrite must not mint a new revision; GET answered revision " +
            $"{Py.Repr(rewritten.RevisionId)}, expected the still-unchanged {Py.Repr(rev)}");
        Ensure(
            Py.Equal(Canon(JsonNode.Parse(rewritten.Policy)), Canon(docById)),
            $"once {Py.Repr(roleName)} is deleted, GetResourcePolicy must otherwise serve the same policy " +
            $"with its Principal rewritten to the role's unique id {Py.Repr(roleId)}; got {Py.Repr(rewritten.Policy)}");
    }
}
