// Translated from behavioral/s3/check_list_objects_v1_delimiter_pages_with_next_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-objects-v1-delimiter-pages-with-next-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectsV1DelimiterPagesWithNextMarker
{
    private static readonly string[] Seed = ["alpha/1.txt", "bravo/2.txt", "charlie/3.txt", "delta/4.txt", "root.txt"];

    /// <summary>
    /// ListObjects (v1) with a delimiter returns NextMarker naming the page's last prefix; resuming
    /// from it skips that prefix and matches ListObjectsV2. With no delimiter, NextMarker is absent.
    /// </summary>
    [Test]
    [DisplayName("s3.list-objects-v1-delimiter-pages-with-next-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        foreach (var key in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        }

        var first = await s3.ListObjectsAsync(new ListObjectsRequest { BucketName = bucket, Delimiter = "/", MaxKeys = 2 });
        Ensure(Prefixes(first).SequenceEqual(["alpha/", "bravo/"]), $"page 1 prefixes were {Py.Repr(Prefixes(first))}");
        Ensure(first.IsTruncated == true, $"page 1 IsTruncated={Py.Repr(first.IsTruncated)}");
        Ensure(
            first.NextMarker == "bravo/",
            $"with a delimiter, NextMarker names the last entry on the page -- the prefix 'bravo/'; got {Py.Repr(first.NextMarker)}");

        var rest = await s3.ListObjectsAsync(new ListObjectsRequest { BucketName = bucket, Delimiter = "/", Marker = first.NextMarker });
        Ensure(Prefixes(rest).SequenceEqual(["charlie/", "delta/"]), $"resuming from 'bravo/' should skip the whole bravo/ prefix; got {Py.Repr(Prefixes(rest))}");
        Ensure(Keys(rest).SequenceEqual(["root.txt"]), $"the root object belongs on page 2, got {Py.Repr(Keys(rest))}");
        Ensure(rest.IsTruncated == false, $"page 2 IsTruncated={Py.Repr(rest.IsTruncated)}");

        var v2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var paged = Prefixes(first).Concat(Prefixes(rest)).ToList();
        Ensure(paged.SequenceEqual(Prefixes(v2)), $"v1 paged to {Py.Repr(paged)} but v2 reports {Py.Repr(Prefixes(v2))}");

        // Without a delimiter NextMarker is withheld even on a truncated page. The .NET SDK fills in a
        // missing NextMarker from the page's last key, so this page is read off the wire.
        var undelimited = await Get(ctx, bucket, "max-keys=2");
        Ensure(undelimited.IsTruncated, $"IsTruncated={Py.Repr(undelimited.Member("IsTruncated"))}");
        Ensure(
            !undelimited.Has("NextMarker"),
            $"ListObjects without a delimiter returned NextMarker={Py.Repr(undelimited.Member("NextMarker"))}; it is only returned when a delimiter is specified");
    }
}
