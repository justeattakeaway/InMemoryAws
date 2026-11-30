// Translated from behavioral/s3/check_list_parts_orders_a_later_lower_numbered_part_first_and_shows_its_overwrite.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-parts-orders-a-later-lower-numbered-part-first-and-shows-its-overwrite</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPartsOrdersALaterLowerNumberedPartFirstAndShowsItsOverwrite
{
    /// <summary>
    /// Each part written is listed by ListParts in ascending part-number order whatever order it
    /// was written in, a re-upload replaces that slot's ETag and size, and an aborted upload lists none.
    /// </summary>
    [Test]
    [DisplayName("s3.list-parts-orders-a-later-lower-numbered-part-first-and-shows-its-overwrite")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lporder-");
        await S3Fidelity.TagBucket(s3, bucket, "list-parts-orders-a-later-lower-numbered-part-first-and-shows-its-overwrite");

        const string key = "ledger/segments.dat";
        var upload = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));

        async Task<List<(int, string, long)>> Listed()
        {
            var resp = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = upload });
            return [.. (resp.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.ETag, p.Size ?? 0))];
        }

        var stored = new SortedDictionary<int, byte[]>();
        foreach (var (number, text) in new[] { (9, Repeat("ninth ", 50)), (4, Repeat("fourth ", 30)), (9, Repeat("ninth-rewritten ", 90)) })
        {
            var body = Encoding.UTF8.GetBytes(text);
            var etag = (await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = upload,
                PartNumber = number,
                InputStream = new MemoryStream(body),
            })).ETag;
            var digest = S3Fidelity.Md5ETag(body);
            Ensure(etag == digest, $"UploadPart {number} returned ETag {Py.Repr(etag)}, expected {Py.Repr(digest)}");
            stored[number] = body;
            var want = stored.Select(kv => (kv.Key, S3Fidelity.Md5ETag(kv.Value), (long)kv.Value.Length)).ToList();
            await Until(ctx, Listed, want, $"after writing part {number}");
        }

        var first = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = upload, MaxParts = 1 });
        var firstNumbers = (first.Parts ?? []).Select(p => p.PartNumber).ToList();
        Ensure(firstNumbers.SequenceEqual([4]), $"a one-part page must start at part 4; got {Py.Repr(firstNumbers)}");
        Ensure(
            first.IsTruncated == true && first.NextPartNumberMarker?.ToString(System.Globalization.CultureInfo.InvariantCulture) == "4",
            $"page one reported IsTruncated={Py.Repr(first.IsTruncated)}, NextPartNumberMarker={Py.Repr(first.NextPartNumberMarker)}");

        var pending = (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = key })).MultipartUploads ?? [];
        Ensure(
            pending.Select(u => u.UploadId).SequenceEqual([upload]),
            $"ListMultipartUploads listed {pending.Count} upload(s) for the key, expected exactly this one");

        await s3.AbortMultipartUploadAsync(bucket, key, upload);
        var gone = await S3Fidelity.Error(() => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = upload }), "the call succeeded");
        Ensure(
            (gone.Code, gone.Message) == ("NoSuchUpload", "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or completed."),
            $"ListParts on the aborted upload returned {S3Fidelity.Repr((gone.Code, gone.Message))}");
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    /// <summary><c>_until(read, want, when)</c>: re-reads ListParts until it lists <paramref name="want"/>, for 30 seconds.</summary>
    private static async Task Until(FidelityContext ctx, Func<Task<List<(int, string, long)>>> read, List<(int, string, long)> want, string when, double budgetSeconds = 30.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (got.SequenceEqual(want))
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"{when}, ListParts listed {Py.Repr(got)}, expected {Py.Repr(want)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
