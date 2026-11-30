// Translated from behavioral/s3/check_directory_bucket_name_zone_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-name-zone-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketNameZoneMismatchRejected
{
    private const string Check = "directory-bucket-name-zone-mismatch-rejected";

    private const int Mib = 1024 * 1024;

    /// <summary>
    /// A directory bucket name must end in --&lt;zone-id&gt;--x-s3 naming the zone it is created in: a
    /// name carrying another zone is refused, while the matching name takes a multipart upload.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-name-zone-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var ctl = ctx.S3Control;
        var zones = S3Fidelity.ExpressZoneIds[ctx.Region];
        Ensure(zones.Length >= 2, $"need two directory-bucket zones in {Py.Repr(ctx.Region)}: {Py.Repr(zones)}");
        var bse = FidelityContext.UniqueName("sim2real-dnz-");

        // The legal neighbour: the name's zone segment matches its Location.
        string? bucket = null;
        string? zone = null;
        var refused = new List<string>();
        foreach (var candidate in zones)
        {
            var name = $"{bse}--{candidate}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(ctl, name, Layout(candidate)));
            if (error is not null)
            {
                refused.Add($"({Py.Repr(candidate)}, {Py.Repr(error.Code)})");
                continue;
            }

            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, name));
            (bucket, zone) = (name, candidate);
            break;
        }

        Ensure(bucket is not null && zone is not null, $"no zone accepted a directory bucket: [{string.Join(", ", refused)}]");

        // The same request whose name names a different zone than its Location.
        var other = zones.First(z => z != zone);
        var wrong = $"{FidelityContext.UniqueName("sim2real-dnz-")}--{other}--x-s3";
        var refusal = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(ctl, wrong, Layout(zone)));
        if (refusal is null)
        {
            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(ctl, wrong));
            throw Fail($"a name naming zone {other} was created in {zone}");
        }

        var got = (refusal.Code, refusal.Message);
        Ensure(got == ("InvalidRequest", "Invalid Name value for Location configuration."), $"the zone-mismatched name gave {S3Fidelity.Repr(got)}");

        // The same read tells a created bucket from the refused name.
        var (present, absent) = (await Head(ctl, bucket), await Head(ctl, wrong));
        Ensure(present == 200, $"HeadBucket on the created bucket gave {present}");
        Ensure(absent == 404, $"HeadBucket on the refused name gave {absent}");

        // The well-formed name serves a two-part multipart upload byte for byte.
        const string key = "parts/assembled.bin";
        var first = Enumerable.Range(0, 5 * Mib).Select(i => (byte)(i % 256)).ToArray();
        var second = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("tail-of-the-object\n", 64)));
        var upload = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));
        var etags = new List<string>();
        foreach (var (n, body) in new[] { (1, first), (2, second) })
        {
            etags.Add(await S3Fidelity.UploadPartETag(s3, bucket, key, upload, n, body));
        }

        await S3Fidelity.Complete(s3, bucket, key, upload, new PartETag(1, etags[0]), new PartETag(2, etags[1]));
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3.DeleteObjectAsync(bucket, key)));

        var read = await S3Fidelity.GetBytes(s3, bucket, key);
        byte[] whole = [.. first, .. second];
        var want = Convert.ToHexStringLower(SHA256.HashData(whole));
        Ensure(
            (read.Length, Convert.ToHexStringLower(SHA256.HashData(read))) == (whole.Length, want),
            $"the assembled object is {read.Length} bytes, expected {whole.Length}");
        var pending = (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? [];
        var stillOpen = pending.Where(u => u.Key == key).Select(u => u.UploadId).ToList();
        Ensure(stillOpen.Count == 0, $"the completed upload is still listed as in progress: {Py.Repr(stillOpen)}");
    }

    private static PutBucketConfiguration Layout(string zone) =>
        S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = Check }]);

    /// <summary><c>_head</c>: the HTTP status HeadBucket answers for the bucket.</summary>
    private static async Task<int> Head(IAmazonS3 ctl, string bucket)
    {
        var (response, error) = await FidelityContext.Capture(() => ctl.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        return error is not null ? (int)error.StatusCode : (int)response!.HttpStatusCode;
    }
}
