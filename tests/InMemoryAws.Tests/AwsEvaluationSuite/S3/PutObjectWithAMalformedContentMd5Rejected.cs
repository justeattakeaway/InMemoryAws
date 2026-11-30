// Translated from behavioral/s3/check_put_object_with_a_malformed_content_md5_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-with-a-malformed-content-md5-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectWithAMalformedContentMd5Rejected
{
    private const string Check = "put-object-with-a-malformed-content-md5-rejected";
    private const string Key = "exports/ledger.csv";
    private static readonly byte[] Payload = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("quarterly ledger export, row 0001..0040\n", 8)));

    /// <summary>
    /// PutObject refuses a Content-MD5 that is not a Base64 128-bit digest and stores nothing,
    /// while the same bytes sent with their true digest are stored and served back unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-with-a-malformed-content-md5-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-md5put-");

        var digest = S3Fidelity.Md5(Payload);
        var malformed = new (string Label, string Value)[]
        {
            ("text outside the Base64 alphabet", "ledger*digest*not*base64"),
            ("Base64 of only the first 8 digest bytes", Convert.ToBase64String(digest[..8])),
        };

        Task<PutObjectResponse> Put(string contentMd5) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Payload),
            MD5Digest = contentMd5,
        });

        foreach (var (label, value) in malformed)
        {
            var got = await S3Fidelity.ErrorPair(() => Put(value), "the request was accepted where a refusal was expected");
            (string?, string?) want = ("InvalidDigest", "The Content-MD5 you specified was invalid.");
            Ensure(got == want, $"PutObject with Content-MD5 as {label} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        }

        var head = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, Key), "the request was accepted where a refusal was expected");
        Ensure(head == ("404", "Not Found"), $"after the refused uploads HeadObject answered {S3Fidelity.Repr(head)}; the key must not exist");
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "exports/" });
        Ensure(listed.KeyCount == 0, $"the refused uploads left keys behind: {Py.Repr((listed.S3Objects ?? []).Select(o => o.Key).ToList())}");

        var stored = await Put(Convert.ToBase64String(digest));
        var hex = Convert.ToHexStringLower(digest);
        Ensure(stored.ETag == $"\"{hex}\"", $"PutObject with the true digest answered ETag {Py.Repr(stored.ETag)}, expected the payload's MD5 {Py.Repr(hex)}");

        using var served = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key });
        var body = await S3Fidelity.ReadBody(served);
        Ensure(body.AsSpan().SequenceEqual(Payload), $"GetObject served {body.Length} bytes that differ from the {Payload.Length} bytes uploaded");
        Ensure(served.ETag == stored.ETag, $"GetObject ETag {Py.Repr(served.ETag)} differs from the upload's {Py.Repr(stored.ETag)}");
    }
}
