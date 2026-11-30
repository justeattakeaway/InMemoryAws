// Translated from behavioral/s3/check_bucket_name_of_sixty_four_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-name-of-sixty-four-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketNameOfSixtyFourCharactersRejected
{
    private const string Check = "bucket-name-of-sixty-four-characters-rejected";
    private const int Longest = 63;

    /// <summary>
    /// A general purpose bucket name of exactly 63 characters is created and usable, while the same
    /// name plus one character (64) is refused with InvalidBucketName and no bucket by that name exists.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucketnamingrules.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-name-of-sixty-four-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var stem = FidelityContext.UniqueName("sim2real-bnlen-");
        var atLimit = stem + new string('0', Longest - stem.Length);
        var overLimit = atLimit + "1";
        Ensure(atLimit.Length == Longest && overLimit.Length == Longest + 1, $"name lengths were {atLimit.Length} and {overLimit.Length}");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, atLimit));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, atLimit));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = atLimit, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = atLimit, Key = "probe.txt", InputStream = new MemoryStream("sixty-three"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, atLimit, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("sixty-three"u8), $"the 63-character bucket served {Py.Repr(body)} for the object just written");

        // Registered before the call: it only acts if the refused create lands after all.
        ctx.OnCleanup(() => S3Fidelity.DropBucketIfCreated(s3, overLimit));
        var error = await FidelityContext.CaptureError(() => s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, overLimit)))
            ?? throw Fail("CreateBucket was expected to be refused but returned a response");
        // The .NET SDK keeps no members of the error document beyond Code and Message: the same
        // CreateBucket, sent over raw HTTP, shows its BucketName.
        var bucketName = await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Put, overLimit, LocationXml(ctx), "BucketName");
        var got = (error.Code, error.Message, bucketName);
        Ensure(got == ("InvalidBucketName", "The specified bucket is not valid.", overLimit),
            $"a 64-character name answered ({Py.Repr(got.Code)}, {Py.Repr(got.Message)}, {Py.Repr(got.bucketName)})");

        // The 64-character name extends the 63-character one, so a listing under the longer name's
        // own 63-character prefix shows whether anything but the control was made.
        var listed = await S3CoreFidelity.ListBucketNames(s3, atLimit);
        Ensure(listed.SequenceEqual([atLimit]), $"buckets listed under the 63-character name were {Py.Repr(listed)}");
    }

    private static string? LocationXml(FidelityContext ctx) => ctx.Region == "us-east-1"
        ? null
        : $"<CreateBucketConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><LocationConstraint>{ctx.Region}</LocationConstraint></CreateBucketConfiguration>";
}
