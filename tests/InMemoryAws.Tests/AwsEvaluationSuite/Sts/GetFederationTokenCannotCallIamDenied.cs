// Translated from behavioral/sts/check_get_federation_token_cannot_call_iam_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-cannot-call-iam-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenCannotCallIamDenied
{
    /// <summary>
    /// A federated session with an allow-all policy can list S3 buckets but IAM rejects it with
    /// InvalidClientTokenId and the exact message: the credential type is refused at authentication.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-cannot-call-iam-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // fn()'s error (code, message); a success raises because the call must be refused.
        static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

        JsonNode? AllowAllPolicy()
        {
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
            };
        }

        async Task WaitCredsActive(Credentials creds, double timeoutS = 120.0, double intervalS = 2.0)
        {
            // Freshly minted temporary credentials are eventually consistent; GetCallerIdentity
            // needs no permissions, so it is a safe liveness probe.
            var probe = ctx.StsClient(credentials: creds);
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                string code = "";
                try
                {
                    await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                    return;
                }
                catch (AmazonServiceException exc)
                {
                    code = exc.ErrorCode;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"federated session credentials never became active within {timeoutS}s (last code={Py.Repr(code)})");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        var fedName = Py.Head(FidelityContext.UniqueName("sim2real-behav-fed-"), 32);
        var resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = fedName, Policy = Dumps(AllowAllPolicy()) });
        var creds = resp.Credentials;
        await WaitCredsActive(creds);

        // Control: the session is live and its policy is honored outside IAM.
        var scopedS3 = ctx.S3Client(credentials: creds);
        await scopedS3.ListBucketsAsync(new ListBucketsRequest());

        var scopedIam = ctx.IamClient(credentials: creds);
        var (code, message) = await Error(() => scopedIam.ListUsersAsync(new ListUsersRequest()));
        Ensure(code == "InvalidClientTokenId", $"GetFederationToken sessions must never be able to call IAM APIs, got code={Py.Repr(code)}");
        Ensure(message == "The security token included in the request is invalid", message);
    }
}
