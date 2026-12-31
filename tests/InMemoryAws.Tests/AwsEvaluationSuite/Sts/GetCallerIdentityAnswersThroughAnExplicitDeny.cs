// Translated from behavioral/sts/check_get_caller_identity_answers_through_an_explicit_deny.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-answers-through-an-explicit-deny</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityAnswersThroughAnExplicitDeny
{
    private const string Check = "get-caller-identity-answers-through-an-explicit-deny";

    private const string Session = "deny-probe";

    /// <summary>
    /// GetCallerIdentity needs no permission: a role whose only policy explicitly denies
    /// sts:GetCallerIdentity still learns its own identity, while the same deny refuses a sibling action.
    /// Reference: https://docs.aws.amazon.com/STS/latest/APIReference/API_GetCallerIdentity.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-answers-through-an-explicit-deny")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var role = Py.Head(FidelityContext.UniqueName("sim2real-gcideny-"), 64);

        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        JsonNode? deny = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Deny",
                ["Action"] = new JsonArray("sts:GetCallerIdentity", "sts:GetAccessKeyInfo"),
                ["Resource"] = "*",
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "deny-identity", PolicyDocument = Dumps(deny) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = "deny-identity" }),
            "NoSuchEntity"));

        JsonNode? stored = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = "deny-identity" })).PolicyDocument);
        stored = Py.IsString(stored) ? JsonNode.Parse(stored!.GetValue<string>()) : stored;
        Ensure(Py.Equal(stored!["Statement"]![0]!["Effect"], "Deny"), $"stored role policy reads {Py.Repr(stored)}");
        Ensure(JsonHas(stored!["Statement"]![0]!["Action"], "sts:GetCallerIdentity"), $"stored policy {Py.Repr(stored)}");

        var session = await Assume(sts, created.Arn);
        var keys = session.Credentials;
        var asRole = ctx.StsClient(credentials: keys);
        var sessionArn = $"arn:aws:sts::{ctx.Account}:assumed-role/{role}/{Session}";
        Ensure(
            session.AssumedRoleUser.Arn == sessionArn,
            $"AssumeRole reported session ARN shape {Py.Repr(session.AssumedRoleUser.Arn.Split("/").ToList()[0])}");

        // The deny is attached before the session is minted; a success means it has not reached STS yet.
        AmazonServiceException? refused = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                await asRole.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = keys.AccessKeyId });
            }
            catch (AmazonServiceException exc)
            {
                refused = exc;
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (attempt + 1), 10)));
        }

        Ensure(refused is not null, "GetAccessKeyInfo was never refused under the explicit deny");
        Ensure(refused!.ErrorCode == "AccessDenied", $"the sibling action denied by the same statement answered code {Py.Repr(refused!.ErrorCode)}");
        // The sentence before the per-request authorization-details pointer states the refusal.
        var stated = refused!.Message.Split(". Go to ", 1 + 1).ToList()[0];
        Ensure(
            stated.StartsWith("User: ", StringComparison.Ordinal) && stated.EndsWith(" is not authorized to perform: sts:GetAccessKeyInfo with an explicit deny in an identity-based policy", StringComparison.Ordinal),
            $"the AccessDenied message does not state the explicit deny ({stated.Length} chars)");

        var me = await asRole.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(me.Account == ctx.Account, "GetCallerIdentity named a different account");
        Ensure(
            me.Arn == sessionArn,
            $"GetCallerIdentity Arn did not name the denied role session (role part {Py.Repr(me.Arn.Split('/').Skip(1).Take(1))}, session part {Py.Repr(me.Arn.Split("/").ToList()[^1])})");
        Ensure(
            me.UserId == $"{created.RoleId}:{Session}",
            $"UserId was not the role id joined to the session name: session part {Py.Repr(me.UserId.Split(":").ToList()[^1])}");
    }

    /// <summary>
    /// AssumeRole, retried while the new role's trust is still propagating.
    /// </summary>
    private static async Task<AssumeRoleResponse> Assume(AmazonSecurityTokenServiceClient sts, string roleArn)
    {
        AmazonServiceException? last = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session, DurationSeconds = 900 });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                last = exc;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2 * (attempt + 1), 10)));
        }

        throw Fail($"the new role never became assumable: {last?.Message}");
    }
}
