// Translated from behavioral/sts/check_refreshed_role_session_gets_a_new_access_key_and_the_earlier_one_keeps_working.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.refreshed-role-session-gets-a-new-access-key-and-the-earlier-one-keeps-working</summary>
[Category("AwsEvaluationSuite")]
public sealed class RefreshedRoleSessionGetsANewAccessKeyAndTheEarlierOneKeepsWorking
{
    private const string Check = "refreshed-role-session-gets-a-new-access-key-and-the-earlier-one-keeps-working";

    private const string Session = "refresh-me";
    // AccessKeyIdType: length 16..128, word characters; temporary keys are documented as ASIA keys.
    private static readonly Regex TempKey = new Regex(@"ASIA\w{12,124}", RegexOptions.CultureInvariant);
    // accessKeySecretType and tokenType carry no length bound: a non-empty run of non-space characters.
    private static readonly Regex Opaque = new Regex(@"\S+", RegexOptions.CultureInvariant);

    /// <summary>
    /// Assuming the same role again under the same session name issues a new access key for the same
    /// assumed-role principal, and the earlier credentials stay valid beside the new ones. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_AssumeRole.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_use-resources.html
    /// </summary>
    [Test]
    [DisplayName("sts.refreshed-role-session-gets-a-new-access-key-and-the-earlier-one-keeps-working")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var account = ctx.Account;
        var partition = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.Split(":").ToList()[1];

        var role = FidelityContext.UniqueName("sim2real-refresh-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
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
        var roleId = created.RoleId;
        Ensure(Py.FullMatch(@"AROA[A-Z0-9]{17}", roleId).Success, $"RoleId has an unexpected shape: {Py.Repr(roleId)}");

        var first = await OnceVisible(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = created.Arn, RoleSessionName = Session }),
            "AccessDenied",
            "the first AssumeRole");
        var second = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = created.Arn, RoleSessionName = Session });

        var principal = $"arn:{partition}:sts::{account}:assumed-role/{role}/{Session}";

        foreach (var (label, answer) in new[] { ("first", first), ("second", second) })
        {
            var user = answer.AssumedRoleUser;
            Ensure(user.Arn == principal, $"the {label} session is {Py.Repr(user.Arn)}");
            Ensure(user.AssumedRoleId == $"{roleId}:{Session}", $"the {label} AssumedRoleId is {Py.Repr(user.AssumedRoleId)}");
            Ensure(
                Py.FullMatch(TempKey, answer.Credentials.AccessKeyId).Success,
                $"the {label} AccessKeyId is not a temporary key of {answer.Credentials.AccessKeyId.Length} characters");

            foreach (var field in new[] { "SecretAccessKey", "SessionToken" })
            {
                var value = (string?)Member(answer.Credentials, field);
                Ensure(
                    value is not null && Py.FullMatch(Opaque, value).Success,
                    $"the {label} {field} is not a non-empty string ({value?.Length ?? 0} characters)");
            }
        }

        var c1 = first.Credentials;
        var c2 = second.Credentials;
        Ensure(c1.AccessKeyId != c2.AccessKeyId, "the refresh reused the earlier access key id");
        Ensure(c1.SecretAccessKey != c2.SecretAccessKey, "the refresh reused the earlier secret");
        Ensure(c1.SessionToken != c2.SessionToken, "the refresh reused the earlier session token");
        Ensure(
            At(c2.Expiration) >= At(c1.Expiration),
            $"the refreshed credentials expire before the earlier ones: {Py.Repr(At(c2.Expiration))} < {Py.Repr(At(c1.Expiration))}");

        // Each key resolves to this account on its own.
        foreach (var (label, creds) in new[] { ("first", c1), ("second", c2) })
        {
            var info = await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = creds.AccessKeyId });
            Ensure(info.Account == account, $"GetAccessKeyInfo of the {label} key named another account shape: {Py.Repr(info.Account)}");
        }

        // Both sets authenticate as the one principal; the refresh revoked nothing.
        var seen = new Dictionary<string, GetCallerIdentityResponse>();

        foreach (var (label, creds) in new[] { ("second", c2), ("first", c1) })
        {
            var session = ctx.StsClient(credentials: creds);
            seen[label] = await OnceVisible(
                () => session.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
                "InvalidClientTokenId",
                $"the {label} credentials");
        }

        foreach (var (label, who) in (seen.Select(x => (x.Key, x.Value))))
        {
            Ensure(who.Arn == principal, $"the {label} credentials resolved to {Py.Repr(who.Arn)}");
            Ensure(
                who.UserId == $"{roleId}:{Session}",
                $"the {label} credentials have UserId {Py.Repr(who.UserId)}");
            Ensure(
                who.Account == account,
                $"the {label} credentials named account {Py.Repr(who.Account)}");
        }
    }

    /// <summary>
    /// `fn()`, retried a bounded few times while IAM still answers `code` for a new identity.
    /// </summary>
    private static async Task<T> OnceVisible<T>(Func<Task<T>> fn, string code, string what)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != code || attempt == 9)
                {
                    throw new FidelityAssertionException($"{what} was refused with {Py.Repr(exc.ErrorCode)}", exc);
                }
            }

            // poll-interval: IAM propagation backoff
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1.5 * (attempt + 1), 8.0)));
        }

        throw Fail($"{what}: retries exhausted");
    }
}
