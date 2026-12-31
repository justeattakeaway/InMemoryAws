// Translated from behavioral/sts/check_userid_deny_naming_an_iam_user_refuses_its_session_token_credentials_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.userid-deny-naming-an-iam-user-refuses-its-session-token-credentials-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class UseridDenyNamingAnIamUserRefusesItsSessionTokenCredentialsDenied
{
    private const string Check = "userid-deny-naming-an-iam-user-refuses-its-session-token-credentials-denied";

    private const string Policy = "userid-gate";
    // A fresh access key or session is refused with these codes until IAM has propagated it.
    private static readonly (string, string) NotYetValid = ("InvalidClientTokenId", "SignatureDoesNotMatch");

    /// <summary>
    /// A Deny on aws:userid equal to an IAM user's unique id refuses the user's GetSessionToken credentials
    /// as it refuses the user's own key; a role-session-form value does not match them. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_disable-perms.html
    /// Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_condition-keys.html#condition-keys-userid
    /// </summary>
    [Test]
    [DisplayName("sts.userid-deny-naming-an-iam-user-refuses-its-session-token-credentials-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        List<IamTag> label = [new IamTag { Key = "sim2real", Value = Check }];
        var user = FidelityContext.UniqueName("sim2real-uidgate-u-");
        var made = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = label })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var userId = made.UserId;
        var userArn = made.Arn;
        Ensure(Py.FullMatch(@"AIDA[A-Z0-9]{16,}", userId).Success, $"the user's unique id is not of the AIDA form: {userId.Length} characters");
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:user/{Regex.Escape(user)}", userArn).Success,
            $"the user's ARN does not name this account and user: {Py.Repr(userArn)}");

        var partition = userArn.Split(":", 2 + 1).ToList()[1];
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        });

        var roles = new Dictionary<string, (string Name, string Arn)>();

        foreach (var part in new[] { "open", "gated" })
        {
            var name = FidelityContext.UniqueName($"sim2real-uidgate-{part}-");
            var arn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = trust, Tags = label })).Role.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
            Ensure(
                Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:role/{Regex.Escape(name)}", arn).Success,
                $"the {part} role's ARN does not name this account and role: {Py.Repr(arn)}");
            roles[part] = (name, arn);
        }

        // One document, so the allow seen working proves both Deny statements are in force too.
        // The open role's Deny uses the role-session form "<id>:*", which a user never matches.
        JsonNode? gate = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "sts:AssumeRole",
                    ["Resource"] = new JsonArray(roles["open"].Arn, roles["gated"].Arn),
                },
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = "sts:AssumeRole",
                    ["Resource"] = roles["open"].Arn,
                    ["Condition"] = new JsonObject { ["StringLike"] = new JsonObject { ["aws:userid"] = $"{userId}:*" } },
                },
                new JsonObject
                {
                    ["Effect"] = "Deny",
                    ["Action"] = "sts:AssumeRole",
                    ["Resource"] = roles["gated"].Arn,
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:userid"] = userId } },
                }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = Policy, PolicyDocument = Dumps(gate) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Policy }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        Ensure(Py.FullMatch(@"AKIA[A-Z0-9]{16,}", keyId).Success, $"the new access key id is not of the AKIA form: {keyId.Length} characters");
        var keySts = ctx.StsClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var minted = await Await(
            ctx,
            () => keySts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 }),
            o => !new[] { NotYetValid.Item1, NotYetValid.Item2 }.Contains(o.Code),
            "the new key being accepted");
        Ensure(minted.Code == "ok", $"GetSessionToken for the user was refused: {Py.Repr((minted.Code, minted.Message))}");
        var temp = minted.Answer!.Credentials;
        Ensure(
            Py.FullMatch(@"ASIA[A-Z0-9]{16,}", temp.AccessKeyId).Success,
            $"GetSessionToken returned a key id not of the ASIA form: {temp.AccessKeyId.Length} characters");
        Ensure(
            !string.IsNullOrEmpty(temp.SessionToken),
            "GetSessionToken returned an empty session token");
        var sessionSts = ctx.StsClient(credentials: new SessionAWSCredentials(
            temp.AccessKeyId,
            temp.SecretAccessKey,
            temp.SessionToken));
        var who = await Await(
            ctx,
            () => sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            o => !new[] { NotYetValid.Item1, NotYetValid.Item2 }.Contains(o.Code),
            "the session being accepted");
        Ensure(who.Code == "ok", $"the session's GetCallerIdentity was refused: {Py.Repr((who.Code, who.Message))}");
        Ensure(
            (who.Answer!.Arn, who.Answer!.UserId) == (userArn, userId),
            $"the session acts as {Py.Repr(who.Answer!.Arn)}; its user id is the user's: {Py.Repr(who.Answer!.UserId == userId)}");

        Func<Task<AssumeRoleResponse>> Assume(AmazonSecurityTokenServiceClient client, string part, string sessionName)
        {
            return () => client.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roles[part].Arn,
                RoleSessionName = sessionName,
                DurationSeconds = 900,
            });
        }

        var openName = roles["open"].Name;
        var gatedArn = roles["gated"].Arn;
        // STS words an AssumeRole denial without naming which policy refused it.
        var sentence = $"User: {userArn} is not authorized to perform: sts:AssumeRole on resource: {gatedArn}";

        foreach (var (which, client) in new[] { ("key", keySts), ("session", sessionSts) })
        {
            var got = await Await(
                ctx,
                Assume(client, "open", $"open-{which}"),
                o => o.Code == "ok",
                $"AssumeRole of the open role through the {which} being allowed");
            var assumed = got.Answer!.AssumedRoleUser.Arn;
            Ensure(
                assumed.EndsWith($":assumed-role/{openName}/open-{which}", StringComparison.Ordinal),
                $"AssumeRole of the open role through the {which} returned session {Py.Repr(assumed)}");

            var (code, _, message) = await Outcome(Assume(client, "gated", $"gated-{which}"));
            Ensure(code != "ok", $"AssumeRole of the role whose Deny names the user's id was allowed through the {which}");
            Ensure(
                (code, message) == ("AccessDenied", WithDetails(sentence, message)),
                $"AssumeRole of the role whose Deny names the user's id, through the {which}, gave {Py.Repr(code)}: {Py.Repr(message)}");
        }
    }

    /// <summary>
    /// `("ok", answer)` or `(code, message)` for one call.
    /// </summary>
    private static async Task<(string Code, T? Answer, string Message)> Outcome<T>(Func<Task<T>> call)
        where T : class
    {
        try
        {
            return ("ok", await call(), "");
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, null, exc.Message);
        }
    }

    /// <summary>
    /// Repeat `call` with backoff until `done(outcome)`; a new user's policy reaches STS late.
    /// </summary>
    private static async Task<(string Code, T? Answer, string Message)> Await<T>(FidelityContext ctx, Func<Task<T>> call, Func<(string Code, T? Answer, string Message), bool> done, string what, double budgetS = 180.0)
        where T : class
    {
        double? left = ctx.TimeLeftSeconds;
        var cap = left is null ? budgetS : Math.Max(5.0, Math.Min(budgetS, left!.Value - 30.0));
        var deadline = FidelityTime.Monotonic() + cap;
        var pause = 2.0;
        (string Code, T? Answer, string Message) last = default;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            last = await Outcome(call);

            if (done(last) || FidelityTime.Monotonic() + pause > deadline)
            {
                break;
            }

            // poll-interval: IAM propagation backoff
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        if (!done(last))
        {
            throw Fail($"{what} never happened; last outcome {Py.Repr((last.Code, last.Message))}");
        }

        return last;
    }

    /// <summary>
    /// `sentence` followed by the authorization-details pointer AWS appends to a denial. The pointer's id
    /// is minted per request, so it is read from `message` and must agree with the console link that
    /// carries it.
    /// </summary>
    private static string WithDetails(string sentence, string message)
    {
        var authId = Py.RSplit(message, " ", 1)[^1];
        var (_, _, rest) = Py.Partition(message, ". Go to ");
        var link = rest.Split(" ", 1 + 1).ToList()[0];
        Ensure(
            link.EndsWith($"#/authorization-details/{authId}", StringComparison.Ordinal),
            $"the denial's console link does not carry its authorization id: {Py.Repr(message)}");
        return $"{sentence}. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }
}
