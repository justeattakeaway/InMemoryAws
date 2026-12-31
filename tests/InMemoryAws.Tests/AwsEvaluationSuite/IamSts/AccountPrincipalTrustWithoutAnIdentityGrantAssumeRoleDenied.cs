// Translated from behavioral/iam__sts/check_account_principal_trust_without_an_identity_grant_assume_role_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSts;

/// <summary>iam__sts.account-principal-trust-without-an-identity-grant-assume-role-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountPrincipalTrustWithoutAnIdentityGrantAssumeRoleDenied
{
    private const string Check = "account-principal-trust-without-an-identity-grant-assume-role-denied";

    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = Check }];
    private const string PolicyName = "may-assume-the-account-trusting-role";
    private const string TailJoin = " for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: ";

    /// <summary>
    /// A trust policy naming the account as principal admits only users whose own identity policy allows
    /// sts:AssumeRole: a policy-less user is refused AccessDenied while a granted twin assumes. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_evaluation-logic-cross-account.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.account-principal-trust-without-an-identity-grant-assume-role-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];
        var roleName = FidelityContext.UniqueName("sim2real-xsvc-trusts-account-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag })).Role;
        ctx.OnCleanup(Deleting(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        Ensure(
            role.Arn == $"arn:{partition}:iam::{ctx.Account}:role/{roleName}",
            $"CreateRole returned an ARN of unexpected form: {Py.Repr(role.Arn)}");
        var (holder, holderSts) = await UserWithKey(ctx, iam, "sim2real-xsvc-granted-", role.Arn);
        var (bare, bareSts) = await UserWithKey(ctx, iam, "sim2real-xsvc-bare-");

        async Task<string> SessionOf(AmazonSecurityTokenServiceClient signer, string session)
        {
            // fixed-wait: IAM shows no condition for a new grant reaching STS, and STS can keep refusing
            // a key it refused early for minutes, so the first AssumeRole is held back briefly.
            await FidelityTime.Delay(TimeSpan.FromSeconds(10));
            var outValue = await WhilePropagating(
                () => signer.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = session, DurationSeconds = 900 }),
                "AccessDenied");
            return outValue.AssumedRoleUser.Arn;
        }

        // Control: the same trust admits a user whose identity policy allows the call.
        var wantHolder = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/granted-session";
        var gotHolder = await SessionOf(holderSts, "granted-session");
        Ensure(gotHolder == wantHolder, $"the granted user's session is {Py.Repr(gotHolder)}, expected {Py.Repr(wantHolder)}");

        // The bare user is trusted through the account principal but holds no identity grant.
        var (code, message) = await Refused(() => bareSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = role.Arn,
            RoleSessionName = "bare-session",
            DurationSeconds = 900,
        }));
        Ensure(
            (code, message) == ("AccessDenied", ExpectedDenial(message, bare.Arn, role.Arn)),
            $"a policy-less user's AssumeRole answered {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = bare.UserName })).PolicyNames ?? []).Count == 0,
            "the refused user gained an inline policy");
    }

    /// <summary>
    /// Teardown running `undo`; the call answering `missing` (not found) is the only pass.
    /// </summary>
    private static Func<Task> Deleting(Func<Task> undo, string missing)
    {
        async Task Go()
        {
            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != missing)
                {
                    throw;
                }
            }
        }

        return Go;
    }

    /// <summary>
    /// The (code, message) `fn` is refused with; if it goes through, the check fails.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, got => $"expected a refusal; the call answered with keys {Py.Repr(got)}");

    /// <summary>
    /// `fn()` repeated with a doubling pause while it raises `code` for a grant still in flight.
    /// </summary>
    private static async Task<T> WhilePropagating<T>(Func<Task<T>> fn, string code, int tries = 9)
    {
        var wait = 1.0;

        foreach (var n in Enumerable.Range(0, tries))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || n == tries - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 10.0);
        }

        throw Fail("unreachable: retries ended with no answer");
    }

    /// <summary>
    /// AssumeRole's implicit-deny text; the console link and authorization id are per request.
    /// </summary>
    private static string ExpectedDenial(string message, string principal, string roleArn)
    {
        var lead = $"User: {principal} is not authorized to perform: sts:AssumeRole on resource: {roleArn}. Go to ";
        var varying = message.StartsWith(lead, StringComparison.Ordinal) ? message[lead.Length..] : "";
        var (link, _, auth) = Py.Partition(varying, TailJoin);
        return $"{lead}{link ?? "<no link>"}{TailJoin}{auth ?? "<no id>"}";
    }

    /// <summary>
    /// One user of the check's own with a single access key, and an STS client signing as it; with
    /// `grant_on` the user holds its AssumeRole grant before the key is first used.
    /// </summary>
    private static async Task<(User, AmazonSecurityTokenServiceClient)> UserWithKey(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix, string? grantOn = null)
    {
        var name = FidelityContext.UniqueName(prefix);
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tag })).User;
        ctx.OnCleanup(Deleting(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));

        if (grantOn is not null)
        {
            await Grant(ctx, iam, name, grantOn!);
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        ctx.OnCleanup(Deleting(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:[\w-]+:iam::{ctx.Account}:user/{Regex.Escape(name)}", user.Arn).Success,
            $"CreateUser returned an ARN of unexpected form: {Py.Repr(user.Arn)}");
        var signer = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var who = await WhilePropagating(() => signer.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(who.Arn == user.Arn, $"the new key signs as {Py.Repr(who.Arn)}, not as its user");
        return (user, signer);
    }

    /// <summary>
    /// Give `user_name` an inline policy allowing sts:AssumeRole on `role_arn` only.
    /// </summary>
    private static async Task Grant(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string userName, string roleArn)
    {
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = roleArn }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = PolicyName, PolicyDocument = Dumps(doc) });
        ctx.OnCleanup(Deleting(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = PolicyName }),
            "NoSuchEntity"));
    }
}
