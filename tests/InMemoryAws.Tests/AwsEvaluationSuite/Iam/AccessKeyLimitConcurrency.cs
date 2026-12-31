// Translated from behavioral/iam/check_access_key_limit_concurrency.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.access-key-limit-concurrency</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccessKeyLimitConcurrency
{
    private const string QuotaMessage = "Cannot exceed quota for AccessKeysPerUser: 2";

    /// <summary>
    /// Racing CreateAccessKey calls for one user: at least 2 succeed, every loser gets LimitExceeded with
    /// the exact quota message, ListAccessKeys holds exactly the winners' keys, a later sequential call
    /// over the cap gets the same error, and calls for the deleted user get the exact NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.access-key-limit-concurrency")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-iam-user-keys-race-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => DeleteUserWithKeys(iam, userName));

        async Task<CreateAccessKeyResponse> Create()
        {
            return await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName });
        }

        (CreateAccessKeyResponse? Answer, Exception? Error)[] results;
        using (ctx.Concurrently())
        {
            results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => FidelityTime.Run(() => Outcome(Create))));
        }

        var nSuccess = results.Count(r => r.Error is null);
        Ensure(nSuccess >= 2, $"the per-user quota of 2 must at minimum be grantable, got {nSuccess}");

        // (a) every loser must report the specific quota error.
        var errorCodes = ConcurrentErrorCodes(results);
        Ensure(
            errorCodes.Count == results.Length - nSuccess,
            $"expected {results.Length - nSuccess} error code(s) for the losing calls, got {errorCodes.Count}: {Py.Repr(errorCodes)}");
        Ensure(errorCodes.All(c => c == "LimitExceeded"), $"expected all losers to see LimitExceeded, got {Py.Repr(errorCodes)}");
        var loserMessages = ConcurrentErrorMessages(results);
        Ensure(
            loserMessages.All(m => m == QuotaMessage),
            $"expected every loser's message to be {Py.Repr(QuotaMessage)}, got {Py.Repr(loserMessages)}");

        // (b) persisted state must exactly match the calls that reported success.
        var succeededIds = results.Where(r => r.Error is null).Select(r => r.Answer!.AccessKey.AccessKeyId).ToHashSet();
        var listedIds = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToHashSet();
        Ensure(
            listedIds.SetEquals(succeededIds),
            $"persisted keys {Py.Repr(listedIds.Order(StringComparer.Ordinal).ToList())} do not match reported successes {Py.Repr(succeededIds.Order(StringComparer.Ordinal).ToList())}");

        // (c) at/over the cap, a subsequent sequential create must be rejected.
        var (code, message) = await Error(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded for a sequential create past the cap, got {code}");
        Ensure(message == QuotaMessage, $"sequential over-cap CreateAccessKey message: {Py.Repr(message)}");

        foreach (var keyId in listedIds)
        {
            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId });
        }

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });

        // the delete above is a free negative assertion: prove the user is gone via an
        // independent read, and that a mutation against the dead user also fails.
        var missingUser = $"The user with name {userName} cannot be found.";
        (code, message) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = userName }));
        Ensure(code == "NoSuchEntity", $"expected the deleted user to be gone from an independent read, got {Py.Repr(code)}");
        Ensure(message == missingUser, $"GetUser on the deleted user message: {Py.Repr(message)}");
        (code, message) = await Error(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName }));
        Ensure(code == "NoSuchEntity", $"expected a mutation against the deleted user to fail with NoSuchEntity, got {Py.Repr(code)}");
        Ensure(message == missingUser, $"CreateAccessKey on the deleted user message: {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded with {Py.Repr(result)}");

    /// <summary>
    /// What `fn` answered, or the exception it raised (captured, NOT re-raised), so the check can assert on
    /// the DISTRIBUTION of outcomes.
    /// </summary>
    private static async Task<(CreateAccessKeyResponse? Answer, Exception? Error)> Outcome(Func<Task<CreateAccessKeyResponse>> fn)
    {
        try
        {
            return (await fn(), null);
        }
        catch (Exception exc)
        {
            return (null, exc);
        }
    }

    /// <summary>
    /// Error codes for the entries that raised; other exceptions than the service's map to their class
    /// name, successes are skipped.
    /// </summary>
    private static List<string> ConcurrentErrorCodes(IEnumerable<(CreateAccessKeyResponse? Answer, Exception? Error)> results) =>
        results.Where(r => r.Error is not null).Select(r => (r.Error as AmazonServiceException)?.ErrorCode ?? r.Error!.GetType().Name).ToList();

    /// <summary>
    /// Error messages for the entries the service refused, in submission order.
    /// </summary>
    private static List<string> ConcurrentErrorMessages(IEnumerable<(CreateAccessKeyResponse? Answer, Exception? Error)> results) =>
        results.Select(r => r.Error).OfType<AmazonServiceException>().Select(e => e.Message).ToList();

    /// <summary>
    /// A user cannot be deleted while it still owns access keys, and a mid-check failure can leave any
    /// number of them behind.
    /// </summary>
    private static async Task DeleteUserWithKeys(AmazonIdentityManagementServiceClient iam, string userName)
    {
        try
        {
            foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
            {
                try
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = k.AccessKeyId });
                }
                catch (AmazonServiceException err)
                {
                    if (err.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }
            }
        }
        catch (AmazonServiceException err)
        {
            if (err.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
