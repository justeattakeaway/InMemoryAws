// Translated from behavioral/s3/check_account_regional_bucket_name_of_64_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.account-regional-bucket-name-of-64-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountRegionalBucketNameOf64CharactersRejected
{
    private const int Longest = 63;

    /// <summary><c>_named(ctx, suffix, length)</c>: a fresh bucket name of exactly <paramref name="length"/> characters ending in the suffix.</summary>
    private static string Named(string suffix, int length)
    {
        var stem = FidelityContext.UniqueName("sim2real-nslen-");
        return stem + new string('a', length - stem.Length - suffix.Length) + suffix;
    }

    /// <summary>
    /// The account-regional suffix counts toward the 63-character bucket name limit: a 63-character
    /// account-regional name is created and stores an object, one of 64 characters is refused.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucketnamingrules.html
    /// </summary>
    [Test]
    [DisplayName("s3.account-regional-bucket-name-of-64-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var suffix = $"-{ctx.Account}-{ctx.Region}-an";
        var atLimit = Named(suffix, Longest);
        var pastLimit = Named(suffix, Longest + 1);
        Ensure(
            (atLimit.Length, pastLimit.Length) == (Longest, Longest + 1),
            $"built names of {atLimit.Length} and {pastLimit.Length} characters");

        await s3.PutBucketAsync(S3AccountRegionalBuckets.CreateRequest(ctx, atLimit));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, atLimit));
        await S3BucketCompare.Put(s3, atLimit, "edge.txt", "sixty-three"u8.ToArray());
        var body = await S3Fidelity.GetBytes(s3, atLimit, "edge.txt");
        Ensure(body.AsSpan().SequenceEqual("sixty-three"u8), $"the 63-character bucket returned {Py.Repr(body)}");

        // Registered first: if the refused create were accepted, this removes what it made.
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, pastLimit));
        var got = await S3AccountRegionalBuckets.Refused(s3, S3AccountRegionalBuckets.CreateRequest(ctx, pastLimit));
        Ensure(
            got == ("InvalidBucketName", "The specified bucket is not valid."),
            $"a 64-character account-regional name answered {S3Fidelity.Repr(got)}");
        var control = await S3Fidelity.HeadBucketStatus(s3, atLimit);
        Ensure(control == 200, $"HeadBucket on the 63-character bucket gave {control}");
        var absent = await S3Fidelity.HeadBucketStatus(s3, pastLimit);
        Ensure(absent == 404, $"after the refusal HeadBucket on the 64-character name gave {absent}");
    }
}
