// Translated from behavioral/s3/check_list_multipart_uploads_negative_max_uploads_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-negative-max-uploads-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsNegativeMaxUploadsRejected
{
    private const string Check = "list-multipart-uploads-negative-max-uploads-rejected";

    /// <summary>
    /// ListMultipartUploads refuses a negative MaxUploads, pages by one at MaxUploads=1, and
    /// caps a page size above 1,000 at 1,000 rather than refusing it.
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-negative-max-uploads-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpumax-");
        var opened = new List<(string, string)>();
        foreach (var key in new[] { "batch/alpha.dat", "batch/omega.dat" })
        {
            opened.Add((key, (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId));
        }

        opened = [.. opened.Order()];
        var full = await Page(1000);
        for (var i = 0; i < 10 && full.Uploads.Count != 2; i++)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2), ctx.CancellationToken);
            full = await Page(1000);
        }

        Ensure(
            full.MaxUploads == 1000 && full.IsTruncated == false && full.Uploads.SequenceEqual(opened),
            $"MaxUploads=1000 must list both uploads untruncated; got {Py.Repr((full.MaxUploads, full.IsTruncated))} and {full.Uploads.Count} uploads");
        var one = await Page(1);
        Ensure(
            one.MaxUploads == 1 && one.IsTruncated == true && one.Uploads.SequenceEqual(opened.Take(1)),
            $"MaxUploads=1 must return the first upload by key and mark the page truncated; got {Py.Repr((one.MaxUploads, one.IsTruncated, one.Uploads))}");
        var capped = await Page(1001);
        Ensure(
            capped.MaxUploads == 1000 && capped.IsTruncated == false && capped.Uploads.SequenceEqual(opened),
            $"MaxUploads=1001 must be capped to a 1,000-upload page; got {Py.Repr((capped.MaxUploads, capped.IsTruncated))}");
        var got = await S3Fidelity.ClientError(
            () => s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, MaxUploads = -1 }),
            "the listing was accepted instead of refused");
        Ensure(
            got == ("InvalidArgument", "Argument max-uploads must be an integer between 0 and 2147483647"),
            $"a negative MaxUploads must be refused with its exact error; got {S3Fidelity.Repr(got)}");
        var after = await Page(1000);
        Ensure(
            after.MaxUploads == full.MaxUploads && after.IsTruncated == full.IsTruncated && after.Uploads.SequenceEqual(full.Uploads),
            $"the uploads changed across the refused listing: {Py.Repr((after.MaxUploads, after.IsTruncated, after.Uploads))}");

        async Task<(int? MaxUploads, bool? IsTruncated, List<(string, string)> Uploads)> Page(int size)
        {
            var resp = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, MaxUploads = size });
            return (resp.MaxUploads, resp.IsTruncated, [.. (resp.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId))]);
        }
    }
}
