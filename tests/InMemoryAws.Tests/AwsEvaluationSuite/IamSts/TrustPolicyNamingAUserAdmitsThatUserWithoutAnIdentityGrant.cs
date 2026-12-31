// Translated from behavioral/iam__sts/check_trust_policy_naming_a_user_admits_that_user_without_an_identity_grant.py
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

/// <summary>iam__sts.trust-policy-naming-a-user-admits-that-user-without-an-identity-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustPolicyNamingAUserAdmitsThatUserWithoutAnIdentityGrant
{
    private const string Check = "trust-policy-naming-a-user-admits-that-user-without-an-identity-grant";

    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = Check }];
    private const string Details = " for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: ";

    /// <summary>
    /// A role whose trust policy names one IAM user ARN lets that user assume it with only its own access
    /// key, no identity policy needed; another policy-less user of the account is refused. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.trust-policy-naming-a-user-admits-that-user-without-an-identity-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (named, namedSts) = await NewUser(ctx, iam, "sim2real-xsvc-named-");
        var (other, otherSts) = await NewUser(ctx, iam, "sim2real-xsvc-other-");

        foreach (var user in new[] { named, other })
        {
            Ensure(
                Py.FullMatch($@"arn:[\w-]+:iam::{ctx.Account}:user/{Regex.Escape(user.UserName)}", user.Arn).Success,
                $"CreateUser returned an ARN of unexpected form: {Py.Repr(user.Arn)}");
        }

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-trusts-user-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = named.Arn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        Role role = (await Settling(
            () => iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag }),
            "MalformedPolicyDocument")).Role;
        ctx.OnCleanup(GoneOk(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = named.UserName })).AttachedPolicies ?? []);
        var inline = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = named.UserName })).PolicyNames ?? []);
        Ensure(
            Py.Equal(attached, Array.Empty<object>()) && inline.Count == 0,
            $"the named user holds policies: {Py.Repr(attached)} {Py.Repr(inline)}");

        // A new access key and a new trust grant each take a moment to reach STS.
        var namedWho = await Settling(() => namedSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(namedWho.Arn == named.Arn, $"the named user's key signs as {Py.Repr(namedWho.Arn)}");
        var sessionName = "named-user-session";
        // fixed-wait: IAM shows no condition for a new grant reaching STS, and STS can keep refusing
        // a key it refused early for minutes, so the first AssumeRole is held back briefly.
        await FidelityTime.Delay(TimeSpan.FromSeconds(10));
        var assumed = await Settling(
            () => namedSts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = sessionName, DurationSeconds = 900 }),
            "AccessDenied");
        var partition = named.Arn.Split(":").ToList()[1];
        var sessionArn = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/{sessionName}";
        Ensure(
            assumed.AssumedRoleUser.Arn == sessionArn,
            $"AssumeRole named session {Py.Repr(assumed.AssumedRoleUser.Arn)}, expected {Py.Repr(sessionArn)}");
        var creds = assumed.Credentials;
        var asRole = ctx.StsClient(credentials: creds);
        var who = await Settling(() => asRole.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(who.Arn == sessionArn, $"the issued credentials sign as {Py.Repr(who.Arn)}, expected {Py.Repr(sessionArn)}");
        Ensure(who.UserId == assumed.AssumedRoleUser.AssumedRoleId, "GetCallerIdentity UserId differs from the AssumedRoleId AssumeRole returned");
        Ensure(who.UserId.StartsWith(role.RoleId + ":", StringComparison.Ordinal), "the session's UserId is not keyed by the role's id");

        // The user the trust policy does not name holds a working key, and is refused.
        var otherWho = await Settling(() => otherSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(otherWho.Arn == other.Arn, $"the second key signs as {Py.Repr(otherWho.Arn)}");
        var (code, message) = await Denied(() => otherSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = role.Arn,
            RoleSessionName = "unnamed-user-session",
            DurationSeconds = 900,
        }));
        Ensure(
            (code, message) == ("AccessDenied", DenialText(message, other.Arn, role.Arn)),
            $"an unnamed user's AssumeRole answered {Py.Repr(code)}: {Py.Repr(message)}");
    }

    /// <summary>
    /// A teardown calling `undo`; only `code` (the resource's not-found) counts as done.
    /// </summary>
    private static Func<Task> GoneOk(Func<Task> undo, string code)
    {
        async Task RunStep()
        {
            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code)
                {
                    throw;
                }
            }
        }

        return RunStep;
    }

    /// <summary>
    /// (code, message) of the refusal `fn` meets; a call that goes through fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, answer => $"the call was expected to be refused; it answered with keys {Py.Repr(answer)}");

    /// <summary>
    /// `fn()`, retried with growing pauses while it raises `waiting_on` (IAM propagation).
    /// </summary>
    private static async Task<T> Settling<T>(Func<Task<T>> fn, string waitingOn, int budget = 9)
    {
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, budget))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != waitingOn || attempt == budget - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 10.0);
        }

        throw Fail("unreachable: the retry loop ended without an answer");
    }

    /// <summary>
    /// The AssumeRole denial for `caller_arn`; only the console link and authorization id vary.
    /// </summary>
    private static string DenialText(string message, string callerArn, string roleArn)
    {
        var head = $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}. Go to ";
        var rest = message.StartsWith(head, StringComparison.Ordinal) ? message[head.Length..] : "";
        var (link, _, authId) = Py.Partition(rest, Details);
        return $"{head}{link ?? "<no link>"}{Details}{authId ?? "<no id>"}";
    }

    /// <summary>
    /// A user of the check's own, with one access key and no policy at all.
    /// </summary>
    private static async Task<(User, AmazonSecurityTokenServiceClient)> NewUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tag })).User;
        ctx.OnCleanup(GoneOk(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        ctx.OnCleanup(GoneOk(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        var sts = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        return (user, sts);
    }
}
