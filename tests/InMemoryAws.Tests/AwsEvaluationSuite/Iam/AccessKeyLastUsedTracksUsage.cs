// Translated from behavioral/iam/check_access_key_last_used_tracks_usage.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.access-key-last-used-tracks-usage</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessKeyLastUsedTracksUsage
{
    private const string Check = "access-key-last-used-tracks-usage";

    /// <summary>
    /// A never-used key reports no LastUsedDate and 'N/A' ServiceName/Region in GetAccessKeyLastUsed. IAM
    /// usage tracking lags minutes to hours, so the post-use 'sts' state is checked only if it appears; an
    /// unconverged response must still be exactly the 'N/A' shape.
    /// </summary>
    [Test]
    [DisplayName("iam.access-key-last-used-tracks-usage")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-akl-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var accessKeyId = key.AccessKeyId;
        var secretKey = key.SecretAccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKeyId }));

        var neverUsed = await iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = accessKeyId });
        Ensure(neverUsed.UserName == userName, $"expected UserName {Py.Repr(userName)}, got {Py.Repr(neverUsed.UserName)}");
        var lu = neverUsed.AccessKeyLastUsed;
        Ensure(lu.LastUsedDate is null, $"expected no LastUsedDate before first use, got {Py.Repr(lu)}");
        Ensure(lu.ServiceName == "N/A", $"expected sentinel ServiceName 'N/A', got {Py.Repr(lu.ServiceName)}");
        Ensure(lu.Region == "N/A", $"expected sentinel Region 'N/A', got {Py.Repr(lu.Region)}");

        // Usage tracking can take minutes to hours, so the poll below is opportunistic.
        var tempSts = ctx.StsClient(credentials: new BasicAWSCredentials(accessKeyId, secretKey));
        await WaitForKeyPropagation(tempSts);
        var identity = await tempSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            identity.Arn.EndsWith($"user/{userName}", StringComparison.Ordinal),
            $"expected the signed call to authenticate as {Py.Repr(userName)}, got {Py.Repr(identity.Arn)}");

        var populated = await PollUntil(
            async () => (await iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = accessKeyId })).AccessKeyLastUsed,
            d => d.LastUsedDate is not null,
            timeoutS: 60.0,
            intervalS: 5.0);

        if (populated.LastUsedDate is not null)
        {
            Ensure(populated.ServiceName == "sts", $"expected ServiceName 'sts' once tracked, got {Py.Repr(populated.ServiceName)}");
            Ensure(populated.Region != "N/A", "expected a real Region once tracked, got sentinel 'N/A'");
        }
        else
        {
            // Not converged yet (the common case): the response must still be the exact not-yet-used
            // shape, so a target that fabricates values once the key is used is still caught.
            Ensure(populated.ServiceName == "N/A", $"not yet converged, but ServiceName is neither tracked nor the sentinel: {Py.Repr(populated)}");
            Ensure(populated.Region == "N/A", $"not yet converged, but Region is neither tracked nor the sentinel: {Py.Repr(populated)}");
        }
    }

    private static async Task<AccessKeyLastUsed> PollUntil(Func<Task<AccessKeyLastUsed>> probe, Func<AccessKeyLastUsed, bool> predicate, double timeoutS = 30.0, double intervalS = 1.5)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = new AccessKeyLastUsed();

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        return last;
    }

    /// <summary>
    /// A just-created access key can take a few seconds to become usable account-wide.
    /// </summary>
    private static async Task WaitForKeyPropagation(AmazonSecurityTokenServiceClient tempSts, double timeoutS = 20.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await tempSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }
}
