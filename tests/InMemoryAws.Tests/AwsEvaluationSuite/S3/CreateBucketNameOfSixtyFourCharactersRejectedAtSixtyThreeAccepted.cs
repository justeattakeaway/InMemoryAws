// Translated from behavioral/s3/check_create_bucket_name_of_sixty_four_characters_rejected_at_sixty_three_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-name-of-sixty-four-characters-rejected-at-sixty-three-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketNameOfSixtyFourCharactersRejectedAtSixtyThreeAccepted
{
    private const int Limit = 63;

    /// <summary>
    /// A general purpose bucket name of exactly 63 characters is created, and the same name with
    /// one more character is refused with InvalidBucketName and creates nothing.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucketnamingrules.html
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-name-of-sixty-four-characters-rejected-at-sixty-three-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var stem = FidelityContext.UniqueName("sim2real-len-");
        var atLimit = (stem + "-" + new string('q', Limit))[..Limit];
        var overLimit = atLimit + "q";
        Ensure((atLimit.Length, overLimit.Length) == (Limit, Limit + 1), $"name lengths were ({atLimit.Length}, {overLimit.Length})");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, atLimit));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, atLimit));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = atLimit, Key = "probe.txt", InputStream = new MemoryStream("at the limit"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, atLimit, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("at the limit"u8), $"the 63-character bucket served {Py.Repr(body)}");

        var error = await FidelityContext.CaptureError(() => s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, overLimit)))
            ?? throw Fail("the call was expected to be refused but succeeded");
        // The .NET SDK keeps no members of the error document beyond Code and Message: the same
        // CreateBucket, sent over raw HTTP, shows its BucketName.
        var location = ctx.Region == "us-east-1"
            ? null
            : $"<CreateBucketConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><LocationConstraint>{ctx.Region}</LocationConstraint></CreateBucketConfiguration>";
        var bucketName = await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Put, overLimit, location, "BucketName");
        var status = (int)error.StatusCode;
        Ensure((error.Code, error.Message, bucketName, status) == ("InvalidBucketName", "The specified bucket is not valid.", overLimit, 400),
            $"CreateBucket with a 64-character name answered {Py.Repr(error.Code)}, {Py.Repr(error.Message)}, status {status}, "
            + $"echoing a {(bucketName ?? string.Empty).Length}-character name");

        var names = await ListedInRegion(ctx, s3, stem);
        Ensure(names.SequenceEqual([atLimit]),
            $"ListBuckets under the run's prefix holds {names.Count} bucket(s) of lengths {Py.Repr(names.Select(n => (object?)n.Length).ToList())}, expected only the 63-character one");
    }

    /// <summary>
    /// <c>_listed</c>: the sorted names <c>list_buckets(Prefix=prefix, BucketRegion=ctx.region)</c>
    /// pages through (ListBuckets answers at once here, so there is nothing to poll for).
    /// </summary>
    private static async Task<List<string>> ListedInRegion(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = prefix, BucketRegion = ctx.Region, ContinuationToken = token });
            names.AddRange((page.Buckets ?? []).Select(b => b.BucketName));
            token = page.ContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        names.Sort(StringComparer.Ordinal);
        return names;
    }
}
