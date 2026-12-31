// Translated from behavioral/sts/check_get_session_token_issued_to_a_user_with_no_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-issued-to-a-user-with-no-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenIssuedToAUserWithNoPolicies
{
    private const string Check = "get-session-token-issued-to-a-user-with-no-policies";

    // A just-created access key is refused until it propagates; these codes mean "not yet".
    private static readonly (string, string) KeyNotReady = ("InvalidClientTokenId", "SignatureDoesNotMatch");

    /// <summary>
    /// An IAM user with no policies at all still gets credentials from GetSessionToken, and they act as
    /// that same user, while a call that does need a permission is refused for it. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/id_credentials_temp_control-access_getsessiontoken.html
    /// Reference: https://docs.aws.amazon.com/STS/latest/APIReference/API_GetSessionToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-issued-to-a-user-with-no-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-gst-nopol-");
        var created = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch(@"AIDA[A-Z0-9]{16,}", created.UserId).Success,
            $"UserId is not a user unique id (AIDA and 16+ upper-case alphanumerics): {created.UserId.Length} chars");
        var userArn = $"arn:aws:iam::{ctx.Account}:user/{user}";

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));

        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []);
        var inline = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []);
        var groups = ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = user })).Groups ?? []);
        Ensure(
            attached.Count == 0 && inline.Count == 0 && groups.Count == 0,
            $"the new user carries policies or groups: {Py.Repr(attached)} {Py.Repr(inline)} {Py.Repr(groups)}");

        var userSts = ctx.StsClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        // GetFederationToken needs sts:GetFederationToken, which nothing grants this user.
        var (code, _, message) = await Settled(() => userSts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = "no-grant" }));
        var expected = Denial(
            $"User: {userArn} is not authorized to perform: sts:GetFederationToken on resource: arn:aws:sts::{ctx.Account}:federated-user/no-grant",
            message);
        Ensure(
            (code, message) == ("AccessDenied", expected),
            $"GetFederationToken for the policy-less user gave {Py.Repr(code)}: {Py.Repr(message)}");

        var (outcome, issued, refusal) = await Settled(() => userSts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 }));
        Ensure(outcome == "ok", $"GetSessionToken for the policy-less user was refused: {refusal}");
        var creds = issued!.Credentials;
        Ensure(
            creds.AccessKeyId != key.AccessKeyId && !string.IsNullOrEmpty(creds.SessionToken),
            "GetSessionToken returned the long-term key or no session token");

        var sessionSts = ctx.StsClient(credentials: new SessionAWSCredentials(
            creds.AccessKeyId,
            creds.SecretAccessKey,
            creds.SessionToken));
        (outcome, var who, refusal) = await Settled(() => sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(outcome == "ok", $"the session credentials were not accepted: {refusal}");
        Ensure(
            (who!.Arn, who!.UserId, who!.Account) == (userArn, created.UserId, ctx.Account),
            $"the session acts as {Py.Repr(who!.Arn)} (user id matches: {Py.Repr(who!.UserId == created.UserId)})");
    }

    /// <summary>
    /// `fn()` once a new key is accepted: an answer or a refusal that is not propagation.
    /// </summary>
    private static async Task<(string Code, T? Answer, string Message)> Settled<T>(Func<Task<T>> fn)
        where T : class
    {
        var delay = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return ("ok", await fn(), "");
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (!new[] { KeyNotReady.Item1, KeyNotReady.Item2 }.Contains(code) || attempt == 9)
                {
                    return (code, null, exc.Message);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// The AccessDenied text `core` plus its per-request details suffix, whose console link must name the
    /// same authorization id the message ends with.
    /// </summary>
    private static string Denial(string core, string message)
    {
        var authId = Py.RSplit(message, " ", 1)[^1];
        var found = Py.Search(@"\. Go to (\S+) for complete details", message);
        var link = found.Success ? found.Groups[1].Value : "<no details link>";
        Ensure(
            link.EndsWith($"/authorization-details/{authId}", StringComparison.Ordinal),
            $"the denial's details link does not name its authorization id: {Py.Repr(message)}");
        return $"{core}. Go to {link} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {authId}";
    }
}
