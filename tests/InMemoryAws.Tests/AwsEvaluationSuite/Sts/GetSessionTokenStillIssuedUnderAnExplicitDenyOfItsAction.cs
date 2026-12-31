// Translated from behavioral/sts/check_get_session_token_still_issued_under_an_explicit_deny_of_its_action.py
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

/// <summary>sts.get-session-token-still-issued-under-an-explicit-deny-of-its-action</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenStillIssuedUnderAnExplicitDenyOfItsAction
{
    private const string Check = "get-session-token-still-issued-under-an-explicit-deny-of-its-action";

    private const string Policy = "token-actions";
    // A fresh access key or session is refused with these codes until IAM has propagated it.
    private static readonly (string, string) NotYetValid = ("InvalidClientTokenId", "SignatureDoesNotMatch");

    /// <summary>
    /// An explicit Deny of sts:GetSessionToken does not stop an IAM user's GetSessionToken, while a Deny in
    /// the same document refuses GetFederationToken: policies do not control the former. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getsessiontoken.html
    /// Reference: https://docs.aws.amazon.com/STS/latest/APIReference/API_GetSessionToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-still-issued-under-an-explicit-deny-of-its-action")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-gstdeny-");
        var made = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var userId = made.UserId;
        var userArn = made.Arn;
        Ensure(Py.FullMatch(@"AIDA[A-Z0-9]{16,}", userId).Success, $"the user's unique id is not of the AIDA form: {userId.Length} characters");
        Ensure(
            Py.FullMatch($@"arn:aws[a-z-]*:iam::{ctx.Account}:user/{Regex.Escape(user)}", userArn).Success,
            $"the user's ARN does not name this account and user: {Py.Repr(userArn)}");
        var partition = userArn.Split(":", 2 + 1).ToList()[1];

        var blocked = $"arn:{partition}:sts::{ctx.Account}:federated-user/blocked";
        // One document, so the allow seen working proves both Deny statements are in force too.
        JsonNode? document = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:GetFederationToken", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "sts:GetSessionToken", ["Resource"] = "*" },
                new JsonObject { ["Effect"] = "Deny", ["Action"] = "sts:GetFederationToken", ["Resource"] = blocked }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = Policy, PolicyDocument = Dumps(document) });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = Policy }),
            "NoSuchEntity"));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }), "NoSuchEntity"));
        Ensure(Py.FullMatch(@"AKIA[A-Z0-9]{16,}", keyId).Success, $"the new access key id is not of the AKIA form: {keyId.Length} characters");
        var keySts = ctx.StsClient(credentials: new BasicAWSCredentials(keyId, key.SecretAccessKey));

        var fed = await Await(
            ctx,
            () => keySts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "open", DurationSeconds = 900 }),
            o => o.Code == "ok",
            "GetFederationToken for an unblocked name being allowed");
        var fedArn = fed.Answer!.FederatedUser.Arn;
        Ensure(fedArn == $"arn:{partition}:sts::{ctx.Account}:federated-user/open", $"GetFederationToken returned federated user {Py.Repr(fedArn)}");

        // A replica still without the document refuses with no explicit deny; wait for one that has it.
        var (code, _, message) = await Await(
            ctx,
            () => keySts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "blocked", DurationSeconds = 900 }),
            o => o.Code != "ok" && o.Message.Contains("with an explicit deny", StringComparison.Ordinal),
            "GetFederationToken for the name its Deny covers being refused");
        var sentence = $"User: {userArn} is not authorized to perform: sts:GetFederationToken on resource: {blocked} with an explicit deny";
        Ensure(
            (code, message) == ("AccessDenied", WithDetails(sentence, message)),
            $"GetFederationToken under the explicit Deny gave {Py.Repr(code)}: {Py.Repr(message)}");

        var issued = await Outcome(() => keySts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 }));
        Ensure(issued.Code == "ok", $"GetSessionToken was refused under a Deny that names its action: {Py.Repr((issued.Code, issued.Message))}");
        var temp = issued.Answer!.Credentials;
        Ensure(
            Py.FullMatch(@"ASIA[A-Z0-9]{16}", temp.AccessKeyId).Success && !string.IsNullOrEmpty(temp.SessionToken),
            $"GetSessionToken returned no temporary key: {temp.AccessKeyId.Length}-character id");
        var sessionSts = ctx.StsClient(credentials: new SessionAWSCredentials(
            temp.AccessKeyId,
            temp.SecretAccessKey,
            temp.SessionToken));
        var who = await Await(
            ctx,
            () => sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()),
            o => !new[] { NotYetValid.Item1, NotYetValid.Item2 }.Contains(o.Code),
            "the session being accepted");
        Ensure(who.Code == "ok", $"the issued session was not accepted: {Py.Repr((who.Code, who.Message))}");
        Ensure(
            (who.Answer!.Arn, who.Answer!.UserId) == (userArn, userId),
            $"the issued session acts as {Py.Repr(who.Answer!.Arn)}; its user id is the user's: {Py.Repr(who.Answer!.UserId == userId)}");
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
    /// Repeat `call` with backoff until `done(outcome)`. A policy change can take minutes to reach STS for
    /// a key it has already seen.
    /// </summary>
    private static async Task<(string Code, T? Answer, string Message)> Await<T>(FidelityContext ctx, Func<Task<T>> call, Func<(string Code, T? Answer, string Message), bool> done, string what, double budgetS = 240.0)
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
