// Translated from behavioral/sts/check_forged_credentials_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.forged-credentials-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ForgedCredentialsRejected
{
    /// <summary>
    /// Syntactically valid but never-issued credentials must be rejected by the auth layer.
    /// </summary>
    [Test]
    [DisplayName("sts.forged-credentials-rejected")]
    [KnownFidelityGap(FidelityGap.Other, "an access key the cloud doesn't know, or no signature at all, acts as the account's root user, so tests can sign with any credentials")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        static Task<(string Code, string Message)> Rejection<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"forged credentials were ACCEPTED, returned {Py.Repr(result)}");

        // Positive control: the identical call, on the same wiring, with the runner's own
        // credentials must succeed -- otherwise a forged-credential rejection below is
        // indistinguishable from an unreachable or broken STS endpoint.
        var identity = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(!string.IsNullOrEmpty(identity.Account), $"positive control failed: {Py.Repr(identity)}");

        var client = ctx.StsClient(credentials: new BasicAWSCredentials("AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY"));
        var (code, message) = await Rejection(() => client.GetCallerIdentityAsync(new GetCallerIdentityRequest()));
        Ensure(code == "InvalidClientTokenId", $"expected credential rejection, got {code}");
        Ensure(message == "The security token included in the request is invalid.", message);
    }
}
