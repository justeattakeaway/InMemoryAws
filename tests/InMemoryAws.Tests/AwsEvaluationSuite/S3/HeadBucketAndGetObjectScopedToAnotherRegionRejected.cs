// Translated from behavioral/s3/check_head_bucket_and_get_object_scoped_to_another_region_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-bucket-and-get-object-scoped-to-another-region-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadBucketAndGetObjectScopedToAnotherRegionRejected
{
    private const string Check = "head-bucket-and-get-object-scoped-to-another-region-rejected";

    /// <summary>Send <paramref name="method"/> <paramref name="path"/> SigV4-signed with a credential scope naming <paramref name="scopeRegion"/>.</summary>
    private static Task<(int Status, Dictionary<string, string> Headers, byte[] Body)> Send(FidelityContext ctx, string scopeRegion, string method, string path)
    {
        var host = $"s3.{ctx.Region}.amazonaws.com";
        var headers = S3Fidelity.SignHeaders(scopeRegion, method, host, path, [], FidelityTime.UtcNow.UtcDateTime);
        return S3Fidelity.Send(ctx, method, $"https://{host}{path}", headers);
    }

    /// <summary>The child elements of an S3 <c>&lt;Error&gt;</c> document, by tag.</summary>
    private static Dictionary<string, string> Error(byte[] body)
    {
        var root = XElement.Parse(Encoding.UTF8.GetString(body));
        Ensure(root.Name.LocalName == "Error", $"expected an <Error> document, got <{root.Name.LocalName}>: {S3Fidelity.Head(body)}");
        return root.Elements().ToDictionary(child => child.Name.LocalName, child => child.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// A HeadBucket and a GetObject sent to the bucket's Regional endpoint but SigV4-scoped to
    /// another Region are refused 400 (HeadBucket bodiless, naming the bucket's Region in a header;
    /// GetObject AuthorizationHeaderMalformed), while the same requests scoped correctly answer 200.
    /// </summary>
    [Test]
    [DisplayName("s3.head-bucket-and-get-object-scoped-to-another-region-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // The wrong scope is us-east-1, the Region a client signs for by default; us-west-2 when the
        // bucket itself lives in us-east-1.
        var wrong = ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2";
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scope-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var body = "scoped read payload"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "scoped.txt", InputStream = new MemoryStream(body) });
        var bucketPath = $"/{bucket}";
        var objectPath = $"{bucketPath}/scoped.txt";

        var headOk = await Send(ctx, ctx.Region, "HEAD", bucketPath);
        Ensure(headOk.Status == 200, $"HeadBucket scoped to the bucket's Region answered {headOk.Status}");
        Ensure(
            headOk.Headers.GetValueOrDefault("x-amz-bucket-region") == ctx.Region,
            $"HeadBucket 200 names Region {Py.Repr(headOk.Headers.GetValueOrDefault("x-amz-bucket-region"))}, "
            + $"expected {Py.Repr(ctx.Region)}");

        var headBad = await Send(ctx, wrong, "HEAD", bucketPath);
        Ensure(
            headBad.Status == 400,
            $"HeadBucket scoped to {Py.Repr(wrong)} at the {Py.Repr(ctx.Region)} endpoint answered "
            + $"{headBad.Status}, expected 400");
        Ensure(headBad.Body.Length == 0, $"the refused HeadBucket carried a body: {S3Fidelity.Head(headBad.Body)}");
        Ensure(
            headBad.Headers.GetValueOrDefault("x-amz-bucket-region") == ctx.Region,
            $"the refused HeadBucket names Region {Py.Repr(headBad.Headers.GetValueOrDefault("x-amz-bucket-region"))}, "
            + $"expected the bucket's {Py.Repr(ctx.Region)}");

        var getBad = await Send(ctx, wrong, "GET", objectPath);
        Ensure(getBad.Status == 400, $"GetObject scoped to {Py.Repr(wrong)} answered {getBad.Status}: {S3Fidelity.Head(getBad.Body, 300)}");
        var err = Error(getBad.Body);
        var expected = (err.GetValueOrDefault("Code"), err.GetValueOrDefault("Region"), err.GetValueOrDefault("Message"));
        Ensure(
            expected == ("AuthorizationHeaderMalformed", ctx.Region, $"The authorization header is malformed; the region '{wrong}' is wrong; expecting '{ctx.Region}'"),
            $"the refused GetObject answered (Code, Region, Message) {Py.Repr(expected)}");
        Ensure(
            !Encoding.Latin1.GetString(getBad.Body).Contains(Encoding.Latin1.GetString(body), StringComparison.Ordinal),
            "the refused GetObject served the object's bytes");

        var getOk = await Send(ctx, ctx.Region, "GET", objectPath);
        Ensure(getOk.Status == 200, $"GetObject scoped to the bucket's Region answered {getOk.Status}: {S3Fidelity.Head(getOk.Body, 300)}");
        Ensure(getOk.Body.SequenceEqual(body), $"GetObject served {Py.Repr(getOk.Body)}, expected {Py.Repr(body)}");
    }
}
