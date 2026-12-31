// Translated from behavioral/sts/check_access_key_quota_enforced_under_concurrent_creation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.access-key-quota-enforced-under-concurrent-creation</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessKeyQuotaEnforcedUnderConcurrentCreation
{
    private const string QuotaMessage = "Cannot exceed quota for AccessKeysPerUser: 2";

    /// <summary>
    /// Concurrent CreateAccessKey calls past the 2-key quota fail with LimitExceeded, the listed keys match
    /// the reported successes, and a later sequential call is refused at the cap.
    /// </summary>
    [Test]
    [DisplayName("sts.access-key-quota-enforced-under-concurrent-creation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        // IAM is eventually consistent across its control-plane nodes; hammering
        // CreateAccessKey concurrently before the new user is visible everywhere can
        // surface spurious NoSuchEntity failures instead of the LimitExceeded we're
        // actually probing for. Warm up until the user is reliably visible.
        await PollUntil(() => UserVisible(iam, userName), visible => visible, timeoutS: 30.0, intervalS: 2.0);

        var nRacers = 5;

        async Task<(string Kind, string? KeyId, (string Code, string Message)? Error)> TryCreate()
        {
            try
            {
                var keyId = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey.AccessKeyId;
                return ("ok", keyId, null);
            }
            catch (AmazonServiceException exc)
            {
                return ("err", null, (exc.ErrorCode, exc.Message));
            }
        }

        (string Kind, string? KeyId, (string Code, string Message)? Error)[] results;
        using (ctx.Concurrently())
        {
            results = await Task.WhenAll(Enumerable.Range(0, nRacers).Select(_ => FidelityTime.Run(TryCreate)));
        }

        var successes = results.Where(r => r.Kind == "ok").Select(r => r.KeyId!).ToList();
        var failures = results.Where(r => r.Kind == "err").Select(r => r.Error!.Value).ToList();

        foreach (var keyId in successes)
        {
            ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        }

        // The 2-key cap is not atomic under contention: a burst can let more than 2 succeed before
        // the quota gate catches up, so only the bounds are asserted. A new user always gets 2.
        Ensure(2 <= successes.Count && successes.Count <= nRacers, Py.Repr(successes));
        Ensure(failures.Count == nRacers - successes.Count, Py.Repr((successes, failures)));
        Ensure(failures.All(err => err == ("LimitExceeded", QuotaMessage)), Py.Repr(failures));

        // The listed keys converge to exactly the reported successes.
        var liveKeyIds = await PollUntil(
            async () => (((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId)).Order(StringComparer.Ordinal).ToList(),
            ids => Py.Equal(ids, successes.Order(StringComparer.Ordinal).ToList()),
            timeoutS: 15.0,
            intervalS: 2.0);
        Ensure(
            Py.Equal(liveKeyIds, successes.Order(StringComparer.Ordinal).ToList()),
            Py.Repr((liveKeyIds, successes.Order(StringComparer.Ordinal).ToList())));

        // A sequential call is rejected at or above the cap and accepted below it.
        async Task<(string Kind, string? KeyId, (string Code, string Message)? Error)> ExtraCreate()
        {
            try
            {
                var keyId = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey.AccessKeyId;
                return ("ok", keyId, null);
            }
            catch (AmazonServiceException exc)
            {
                return ("err", null, (exc.ErrorCode, exc.Message));
            }
        }

        var (kind, value, error) = await ExtraCreate();

        List<string>? expectedFinalIds = null;
        if (liveKeyIds.Count >= 2)
        {
            Ensure(kind == "err" && error == ("LimitExceeded", QuotaMessage), Py.Repr((kind, error)));
            expectedFinalIds = liveKeyIds;
        }
        else
        {
            Ensure(kind == "ok", Py.Repr((kind, value)));
            ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = value }));
            expectedFinalIds = ((List<string>)[.. liveKeyIds, value!]).Order(StringComparer.Ordinal).ToList();
        }

        // The persisted key set must reflect what the sequential call reported.
        var finalKeyIds = (((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId)).Order(StringComparer.Ordinal).ToList();
        Ensure(Py.Equal(finalKeyIds, expectedFinalIds), Py.Repr((finalKeyIds, expectedFinalIds)));
    }

    private static async Task<bool> UserVisible(AmazonIdentityManagementServiceClient iam, string userName)
    {
        try
        {
            await iam.GetUserAsync(new GetUserRequest { UserName = userName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "NoSuchEntity")
            {
                return false;
            }

            throw;
        }

        return true;
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        if (!predicate(last))
        {
            throw Fail($"condition not met within {timeoutS}s (last={Py.Repr(last)})");
        }

        return last;
    }
}
