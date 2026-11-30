// Translated from behavioral/s3/check_list_parts_rejects_a_non_numeric_part_number_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-parts-rejects-a-non-numeric-part-number-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPartsRejectsANonNumericPartNumberMarker
{
    private const string Check = "list-parts-rejects-a-non-numeric-part-number-marker";

    /// <summary>
    /// ListParts refuses a part-number-marker that is not a part number, and the upload's parts are
    /// unchanged; a numeric marker no response issued still resumes after that number.
    /// </summary>
    [Test]
    [DisplayName("s3.list-parts-rejects-a-non-numeric-part-number-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lpmark-");
        const string key = "staged/archive.bin";
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));
        var bodies = new SortedDictionary<int, byte[]> { [2] = S3Fidelity.RepeatText("second-slot ", 40), [5] = S3Fidelity.RepeatText("fifth-slot ", 70) };
        foreach (var (number, body) in bodies)
        {
            await S3Fidelity.UploadPartETag(s3, bucket, key, upload, number, body);
        }

        List<(int, string, long)> want = [.. bodies.Select(b => (b.Key, $"\"{S3Fidelity.Md5Hex(b.Value)}\"", (long)b.Value.Length))];
        var before = Rows(await Listing());
        Ensure(before.SequenceEqual(want), $"ListParts before the refusal listed {Py.Repr(before)}, expected {Py.Repr(want)}");
        var resumed = await Listing("3");
        Ensure(
            Rows(resumed).SequenceEqual(want.Skip(1)),
            $"marker 3, which no response issued, must resume after part 3 and list only part 5; got {Py.Repr(Rows(resumed))}");
        var echoed = resumed.PartNumberMarker?.ToString(CultureInfo.InvariantCulture);
        Ensure(echoed == "3", $"the response echoed PartNumberMarker={Py.Repr(echoed)}, expected '3'");

        // boto3 types the marker as an integer and its check turns validation off; the .NET SDK types it as a string.
        var refused = await S3Fidelity.ErrorWithStatus(() => Listing("second"), "the listing was accepted");
        Ensure(
            refused == ("InvalidArgument", 400, "Provided part-number-marker not an integer or within integer range"),
            $"a non-numeric part-number-marker returned {S3Fidelity.Repr(refused)}");
        var after = Rows(await Listing());
        Ensure(after.SequenceEqual(want), $"the refused listing changed the upload's parts to {Py.Repr(after)}");
        var again = await Listing("2");
        Ensure(Rows(again).SequenceEqual(want.Skip(1)), $"after the refusal, marker 2 must list only part 5; got {Py.Repr(Rows(again))}");

        Task<ListPartsResponse> Listing(string? marker = null) =>
            s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = upload, PartNumberMarker = marker });
    }

    /// <summary>(PartNumber, ETag, Size) of each listed part, in the order the response gave them.</summary>
    private static List<(int, string, long)> Rows(ListPartsResponse resp) =>
        [.. (resp.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.ETag, p.Size ?? 0))];
}
