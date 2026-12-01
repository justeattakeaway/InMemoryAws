// Translated from behavioral/s3/check_restore_reissued_with_fewer_days_shortens_expiry_from_now.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-reissued-with-fewer-days-shortens-expiry-from-now</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreReissuedWithFewerDaysShortensExpiryFromNow
{
    /// <summary>An Expedited retrieval from S3 Glacier Flexible Retrieval is documented at 1-5 minutes.</summary>
    private const double RestoreTimeoutS = 600.0;
    private const string Key = "ledger/2019.csv";
    private const int FirstDays = 4;
    private const int SecondDays = 1;
    private static readonly byte[] Body = "year,total\n2019,4410\n"u8.ToArray();

    /// <summary>
    /// Re-issuing RestoreObject on an already restored copy answers 200 and recomputes the expiry
    /// from the time of the new request, so fewer days move the expiry earlier, not later.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-reissued-with-fewer-days-shortens-expiry-from-now")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most max(10 s, time_left() - 60 s), 10 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstshort-");
        await S3Fidelity.PutArchived(s3, bucket, Key, Body);

        var first = await S3Fidelity.RestoreStatus(s3, bucket, Key, FirstDays, "Expedited");
        Ensure(first == 202, $"the first restore answered {first}, expected 202");
        var restored = await Poll(
            ctx, () => RestoreHeader(s3, bucket), h => h.Contains("ongoing-request=\"false\"", StringComparison.Ordinal),
            "the first restore completing", RestoreTimeoutS);
        var firstExpiry = Expiry(restored);
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.SequenceEqual(Body), $"the restored copy returned {Py.Repr(body)}, expected {Py.Repr(Body)}");

        var before = FidelityTime.UtcNow;
        var again = await S3Fidelity.RestoreStatus(s3, bucket, Key, SecondDays);
        var after = FidelityTime.UtcNow;
        Ensure(again == 200, $"re-issuing the restore of a restored copy answered {again}, expected 200");

        // The new period counts from the re-issue: midnight after (now + 1 day), whichever side of a
        // midnight the request landed on while it was in flight.
        var span = TimeSpan.FromDays(SecondDays);
        var expected = new HashSet<DateTimeOffset> { S3Fidelity.NextUtcMidnight(before + span), S3Fidelity.NextUtcMidnight(after + span) };
        var updated = await Poll(
            ctx, () => RestoreHeader(s3, bucket),
            h => h.Contains("ongoing-request=\"false\"", StringComparison.Ordinal) && Expiry(h) != firstExpiry,
            "the re-issued restore changing the expiry", 120.0);
        var secondExpiry = Expiry(updated);
        Ensure(
            expected.Contains(secondExpiry),
            $"after re-issuing with Days={SecondDays} the expiry is {secondExpiry:O}, expected one of [{string.Join(", ", expected.Order().Select(e => e.ToString("O")))}]");
        Ensure(secondExpiry < firstExpiry, $"fewer days left the expiry at {secondExpiry:O}, not before the first restore's {firstExpiry:O}");
        var still = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(still.SequenceEqual(Body), $"after the re-issue the restored copy returned {Py.Repr(still)}");
    }

    private static async Task<string> RestoreHeader(AmazonS3Client s3, string bucket) =>
        await S3Fidelity.RestoreHeader(s3, bucket, Key) ?? "";

    private static DateTimeOffset Expiry(string header) =>
        S3Fidelity.RestoreExpiry(header) ?? throw Fail($"the Restore header carries no expiry-date: {Py.Repr(header)}");

    /// <summary><c>_poll(ctx, read, done, what, budget_s)</c>: backs off from 2 s to 15 s.</summary>
    private static async Task<string> Poll(FidelityContext ctx, Func<Task<string>> read, Func<string, bool> done, string what, double budgetS)
    {
        var budget = Math.Max(10.0, Math.Min(budgetS, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var pause = 2.0;
        while (true)
        {
            var seen = await read();
            if (done(seen))
            {
                return seen;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{what} not reached within {budget:F0}s; last read {Py.Repr(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(15.0, pause * 1.5);
        }
    }
}
