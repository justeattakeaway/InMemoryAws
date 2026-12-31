// Translated from behavioral/sts/check_get_federation_token_without_policy_denies_actions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-without-policy-denies-actions</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenWithoutPolicyDeniesActions
{
    // New temporary credentials are eventually consistent and can be rejected with these codes for
    // several seconds regardless of policy; they are retried, never asserted.
    private static readonly (string, string) PropagationTransients = ("InvalidClientTokenId", "InvalidAccessKeyId");

    /// <summary>
    /// A policy-less GetFederationToken session is refused s3:ListAllMyBuckets with AccessDenied, and the
    /// identical call on a token carrying an allow policy succeeds.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-without-policy-denies-actions")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session with no session policy may still list buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;
        var s3 = ctx.S3;

        async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 3.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (true)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not reached within {timeoutS}s; last observed {Py.Repr(last)}");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        // Poll fn() past propagation transients; returns the refusal's (code, message). Raises the moment fn() succeeds,
        // so a success never hides behind a code mismatch.
        async Task<(string, string)?> StableDenial<T>(Func<Task<T>> fn, double timeoutS = 90.0)
        {
            async Task<(string, string)?> Probe()
            {
                T result = default!;
                try
                {
                    result = await fn();
                }
                catch (AmazonServiceException exc)
                {
                    var err = exc;
                    return (err.ErrorCode, err.Message);
                }

                throw Fail($"expected the policy-less federation token to be refused, but the call SUCCEEDED and returned {Py.Repr(result)}");
            }

            return await Poll(
                Probe,
                r => !new[] { PropagationTransients.Item1, PropagationTransients.Item2 }.Contains(r!.Value.Item1),
                timeoutS,
                description: "error code stabilises past credential propagation");
        }

        string code = "";
        // Poll fn() until it succeeds. Raises immediately on a non-transient denial -- a positive control must fail
        // loudly, not time out silently.
        async Task<string?> StableSuccess(Func<Task> fn, string what = "call", double timeoutS = 90.0)
        {
            async Task<string?> Probe()
            {
                try
                {
                    await fn();
                }
                catch (AmazonServiceException exc)
                {
                    var code = exc.ErrorCode;

                    if (new[] { PropagationTransients.Item1, PropagationTransients.Item2 }.Contains(code))
                    {
                        return code;
                    }

                    throw new FidelityAssertionException($"expected {what} to be permitted by the supplied Policy, got {Py.Repr(code)}", exc);
                }

                return null;
            }

            return await Poll(Probe, c => c is null, timeoutS, description: $"{what} became permitted");
        }

        // Positive control: the ambient caller has s3 access, so a later denial is the policy's.
        try
        {
            await s3.ListBucketsAsync(new ListBucketsRequest());
        }
        catch (AmazonServiceException exc)
        {
            throw new FidelityAssertionException(
                $"positive control failed: the ambient caller could not list its own buckets ({Py.Repr(exc.ErrorCode)}); cannot attribute a later denial to the federation token's missing policy",
                exc);
        }

        var name = FidelityContext.UniqueName("sim2real-behav-fed-");
        var resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest { Name = name, DurationSeconds = 900 });
        var fedS3 = ctx.S3Client(credentials: resp.Credentials);
        var fedArn = resp.FederatedUser.Arn;

        // S3 rather than IAM: federation sessions can never call IAM, so an IAM refusal would not
        // show that permissions derive from the missing policy.
        (code, var message) = (await StableDenial(() => fedS3.ListBucketsAsync(new ListBucketsRequest())))!.Value;
        Ensure(
            code == "AccessDenied",
            $"expected a policy-less federation token to be refused s3:ListAllMyBuckets with AccessDenied, got {Py.Repr(code)}");
        var expectedMessage = $"User: {fedArn} is not authorized to perform: s3:ListAllMyBuckets because no session policy allows the s3:ListAllMyBuckets action";
        Ensure(message == expectedMessage, $"expected the refusal message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // The identical call on a token whose Policy allows it must succeed.
        var allowPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        });
        var restored = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Policy = allowPolicy,
            DurationSeconds = 900,
        });
        var fedS3Restored = ctx.S3Client(credentials: restored.Credentials);
        await StableSuccess(
            () => fedS3Restored.ListBucketsAsync(new ListBucketsRequest()),
            what: "s3:ListAllMyBuckets allowed by the supplied Policy");
    }
}
