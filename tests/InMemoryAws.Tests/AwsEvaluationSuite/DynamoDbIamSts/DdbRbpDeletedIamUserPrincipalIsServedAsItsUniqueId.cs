// Translated from behavioral/dynamodb__iam__sts/check_ddb_rbp_deleted_iam_user_principal_is_served_as_its_unique_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbPolicyEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.ddb-rbp-deleted-iam-user-principal-is-served-as-its-unique-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDeletedIamUserPrincipalIsServedAsItsUniqueId
{
    private const string Check = "dynamodb__iam__sts.ddb-rbp-deleted-iam-user-principal-is-served-as-its-unique-id";

    /// <summary>
    /// Once the IAM user a table policy names is deleted, GetResourcePolicy serves that principal as the
    /// user's AIDA unique id instead of its ARN, so a recreated same-name user is not silently granted.
    /// Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_identifiers.html#identifiers-unique-ids
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.ddb-rbp-deleted-iam-user-principal-is-served-as-its-unique-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var arn = (await MakeTable(ctx, FidelityContext.UniqueName("sim2real-rbp-uid-"), Check)).TableArn;
        var user = FidelityContext.UniqueName("sim2real-rbp-user-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var userArn = created.Arn;
        var uid = created.UserId;
        Ensure(uid.StartsWith("AIDA", StringComparison.Ordinal), $"an IAM user's unique id starts AIDA; CreateUser returned {Py.Repr(uid)}");

        var doc = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:PutItem"], userArn);
        var rev = await PutPolicyNewPrincipal(ddb, arn, doc);
        var named = JsonNode.Parse((await AwaitRevision(ddb, arn, rev)).Policy);
        Ensure(
            Py.Equal(
                named!["Statement"]!.AsArray().Select(s => s!["Principal"]).ToList(),
                new List<JsonNode?> { new JsonObject { ["AWS"] = userArn } }),
            $"control: while the user exists the policy names it by ARN, served {Py.Repr(named!["Statement"])}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        var served = await S3ProfileEstate.Poll(
            async () => JsonNode.Parse((await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn })).Policy),
            d => !Py.Equal(d!["Statement"]![0]!["Principal"], new JsonObject { ["AWS"] = userArn }),
            timeoutS: 300.0,
            intervalS: 10.0,
            description: "the deleted user's ARN stops appearing in the table policy");
        Ensure(
            Py.Equal(served!["Statement"]![0]!["Principal"], new JsonObject { ["AWS"] = uid }),
            $"a deleted principal is served by its unique id {Py.Repr(uid)}; got {Py.Repr(served!["Statement"]![0]!["Principal"])}");
        var rest = WithoutPrincipal(served["Statement"]![0]);
        Ensure(
            Py.Equal(Canon(new JsonObject { ["Statement"] = new JsonArray((JsonNode)rest.DeepClone()) })["Statement"]![0], WithoutPrincipal(Canon(doc)["Statement"]![0])),
            $"only the principal may change; the rest of the statement became {Py.Repr(rest)}");
    }

    private static JsonObject WithoutPrincipal(JsonNode? statement)
    {
        var rest = statement!.DeepClone().AsObject();
        rest.Remove("Principal");
        return rest;
    }
}
