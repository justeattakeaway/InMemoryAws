// Translated from behavioral/sts/check_get_caller_identity_rejects_tampered_session_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-rejects-tampered-session-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityRejectsTamperedSessionToken
{
    private const string InvalidTokenMessage = "The security token included in the request is invalid";

    /// <summary>
    /// A genuinely issued temporary session, with one character flipped inside its session token, is
    /// rejected InvalidClientTokenId rather than being honoured as the issuing identity.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-rejects-tampered-session-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var issued = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 })).Credentials;

        Dictionary<string, object?> Identity(GetCallerIdentityResponse response)
        {
            return new[] { "Arn", "Account", "UserId" }.ToDictionary(k => k, k => Member(response, k));
        }

        // Positive control: the untampered session authenticates fine.
        var liveClient = ClientFor(ctx, issued);
        var control = Identity(await liveClient.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(control["Account"] is not null, $"positive control failed: {Py.Repr(control)}");

        var token = issued.SessionToken;
        var mid = token.Length / 2;
        var tamperedChar = token[mid].ToString() != "X" ? "X" : "Y";
        var tamperedToken = Py.Head(token, mid) + tamperedChar + token[(mid + 1)..];
        Ensure(tamperedToken != token, "tampering the session token was a no-op");

        var tamperedClient = ClientFor(ctx, new SessionAWSCredentials(issued.AccessKeyId, issued.SecretAccessKey, tamperedToken));
        var (code, message) = await Error(() => tamperedClient.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(code == "InvalidClientTokenId", $"expected InvalidClientTokenId for a tampered session token, got {Py.Repr(code)}");
        Ensure(message == InvalidTokenMessage, message);

        // The untampered session is still honoured: the rejection is specific to the tampered
        // token, not a side effect that broke the whole session.
        var restored = Identity(await liveClient.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(
            Py.Equal(restored, control),
            $"the untampered session stopped authenticating after the tampered one was refused: expected {Py.Repr(control)}, got {Py.Repr(restored)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects a tampered session token with InvalidClientTokenId, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// A client signed with the given temporary credentials.
    /// </summary>
    private static AmazonSecurityTokenServiceClient ClientFor(FidelityContext ctx, AWSCredentials creds)
    {
        return ctx.StsClient(credentials: creds);
    }
}
