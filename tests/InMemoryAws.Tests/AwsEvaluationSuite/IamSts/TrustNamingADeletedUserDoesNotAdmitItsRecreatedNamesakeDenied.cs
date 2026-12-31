// Translated from behavioral/iam__sts/check_trust_naming_a_deleted_user_does_not_admit_its_recreated_namesake_denied.py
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

/// <summary>iam__sts.trust-naming-a-deleted-user-does-not-admit-its-recreated-namesake-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustNamingADeletedUserDoesNotAdmitItsRecreatedNamesakeDenied
{
    private const string Check = "trust-naming-a-deleted-user-does-not-admit-its-recreated-namesake-denied";

    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = Check }];
    private const string AuthTail = " for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: ";

    /// <summary>
    /// A trust policy binds a named user by its unique id: once that user is deleted the trust shows the
    /// old id, and a new user given the same name is refused until the trust names it again. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_principal.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.trust-naming-a-deleted-user-does-not-admit-its-recreated-namesake-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-xsvc-namesake-");
        var (first, firstKey, firstSts) = await MakeUser(ctx, iam, userName);

        var roleName = FidelityContext.UniqueName("sim2real-xsvc-trusts-namesake-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = first.Arn },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        Role role = (await Backoff(
            () => iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag }),
            "MalformedPolicyDocument")).Role;
        ctx.OnCleanup(Undo(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));

        async Task<string> Assumes(AmazonSecurityTokenServiceClient sts, string session)
        {
            // fixed-wait: IAM shows no condition for a new grant reaching STS, and STS can keep refusing
            // a key it refused early for minutes, so the first AssumeRole is held back briefly.
            await FidelityTime.Delay(TimeSpan.FromSeconds(10));
            var outValue = await Backoff(
                () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role.Arn, RoleSessionName = session, DurationSeconds = 900 }),
                "AccessDenied");
            return outValue.AssumedRoleUser.Arn;
        }

        var partition = role.Arn.Split(":").ToList()[1];
        var sessionPrefix = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/";
        var got = await Assumes(firstSts, "first-user");
        Ensure(got == sessionPrefix + "first-user", $"the trusted user's session is {Py.Repr(got)}");

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = firstKey });
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        (string, string)? gone = null;
        // the delete may take a moment to show in reads
        foreach (var _ in Enumerable.Range(0, 15))
        {
            try
            {
                await iam.GetUserAsync(new GetUserRequest { UserName = userName });
            }
            catch (AmazonServiceException exc)
            {
                gone = (exc.ErrorCode, exc.Message);
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(gone == ("NoSuchEntity", $"The user with name {userName} cannot be found."), $"GetUser of the deleted user answered {Py.Repr(gone)}");

        // IAM rewrites the stored principal to the deleted user's unique id; the rewrite may lag.
        var shown = await PrincipalBecomes(iam, roleName, first.UserId);
        Ensure(Py.Equal(shown, first.UserId), $"the trust names {Py.Repr(shown)}, expected the deleted user's unique id");

        var (second, _, secondSts) = await MakeUser(ctx, iam, userName);
        Ensure(second.Arn == first.Arn, "the recreated user should carry the same ARN");
        Ensure(second.UserId != first.UserId, "the recreated user reused the deleted user's unique id");
        var (code, message) = await ErrorOf(() => secondSts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = role.Arn,
            RoleSessionName = "second-user",
            DurationSeconds = 900,
        }));
        Ensure(
            (code, message) == ("AccessDenied", NotAuthorized(message, second.Arn, role.Arn)),
            $"the namesake's AssumeRole answered {Py.Repr(code)}: {Py.Repr(message)}");

        // Naming the ARN again binds the trust to the new user. STS may keep refusing the key it has
        // just refused for minutes, so the new user signs the identical call with a fresh key.
        // IAM refuses a principal it cannot resolve yet, as it does for a just-created user.
        await Backoff(
            () => iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = Dumps(trust) }),
            "MalformedPolicyDocument");
        var rebound = await PrincipalBecomes(iam, roleName, second.Arn);
        Ensure(Py.Equal(rebound, second.Arn), $"after the update the trust names {Py.Repr(rebound)}, expected the user ARN");
        var (_, freshSts) = await Signer(ctx, iam, second);
        got = await Assumes(freshSts, "second-user");
        Ensure(got == sessionPrefix + "second-user", $"the re-trusted namesake's session is {Py.Repr(got)}");
    }

    /// <summary>
    /// Teardown calling `fn`; the resource's own not-found `absent` is the only tolerated code.
    /// </summary>
    private static Func<Task> Undo(Func<Task> fn, string absent)
    {
        async Task Call()
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != absent)
                {
                    throw;
                }
            }
        }

        return Call;
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; a call that succeeds fails the check.
    /// </summary>
    private static async Task<(string, string)> ErrorOf(Func<Task<AssumeRoleResponse>> fn)
    {
        AssumeRoleResponse reply = default!;
        try
        {
            reply = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail($"the call should have been refused; it answered with keys {Py.Repr(reply)}");
    }

    /// <summary>
    /// `fn()` with doubling pauses while it raises `transient`, a change still reaching STS.
    /// </summary>
    private static async Task<T> Backoff<T>(Func<Task<T>> fn, string transient, int attempts = 9)
    {
        var pause = 1.0;

        foreach (var n in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != transient || n == attempts - 1)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 10.0);
        }

        throw Fail("unreachable: no attempt returned");
    }

    /// <summary>
    /// AssumeRole's refusal text for `caller`; the console link and authorization id are minted per call.
    /// </summary>
    private static string NotAuthorized(string message, string caller, string roleArn)
    {
        var start = $"User: {caller} is not authorized to perform: sts:AssumeRole on resource: {roleArn}. Go to ";
        var minted = message.StartsWith(start, StringComparison.Ordinal) ? message[start.Length..] : "";
        var (link, _, auth) = Py.Partition(minted, AuthTail);
        return $"{start}{link ?? "<no link>"}{AuthTail}{auth ?? "<no id>"}";
    }

    /// <summary>
    /// User `name` with one access key, and an STS client that signs as it once the key is live.
    /// </summary>
    private static async Task<(User, string, AmazonSecurityTokenServiceClient)> MakeUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name)
    {
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = Tag })).User;
        ctx.OnCleanup(Undo(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        Ensure(Py.FullMatch(@"AIDA[A-Z0-9]{16,}", user.UserId).Success, $"unexpected UserId shape {Py.Repr(user.UserId)}");
        var (keyId, sts) = await Signer(ctx, iam, user);
        return (user, keyId, sts);
    }

    /// <summary>
    /// A new access key for `user` and an STS client signing with it, once the key is live.
    /// </summary>
    private static async Task<(string, AmazonSecurityTokenServiceClient)> Signer(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, User user)
    {
        var name = user.UserName;
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        ctx.OnCleanup(Undo(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));
        var sts = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
        var who = await Backoff(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()), "InvalidClientTokenId");
        Ensure(who.Arn == user.Arn, $"the new key signs as {Py.Repr(who.Arn)}, not as its user");
        return (key.AccessKeyId, sts);
    }

    /// <summary>
    /// The single AWS principal the role's trust policy names, as IAM stores it now.
    /// </summary>
    private static async Task<JsonNode?> TrustedPrincipal(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        JsonNode? doc = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument);
        doc = Py.IsString(doc) ? JsonNode.Parse(doc!.GetValue<string>()) : doc;
        return doc!["Statement"]![0]!["Principal"]!["AWS"];
    }

    /// <summary>
    /// The trusted principal, read every 2 s until it equals `want` or `reads` run out.
    /// </summary>
    private static async Task<JsonNode?> PrincipalBecomes(AmazonIdentityManagementServiceClient iam, string roleName, string want, int reads = 15)
    {
        var shown = await TrustedPrincipal(iam, roleName);

        foreach (var _ in Enumerable.Range(0, reads))
        {
            if (Py.Equal(shown, want))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            shown = await TrustedPrincipal(iam, roleName);
        }

        return shown;
    }
}
