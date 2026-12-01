// Translated from behavioral/s3/check_post_form_with_two_file_parts_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-form-with-two-file-parts-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostFormWithTwoFilePartsRejected
{
    private const string Check = "post-form-with-two-file-parts-rejected";

    /// <summary>
    /// A browser POST upload carries exactly one file: a form with two <c>file</c> parts is refused and
    /// stores nothing, while the same signed fields with one part upload its bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-HTTPPOSTForms.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-form-with-two-file-parts-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-postpair-");

        var first = Encoding.UTF8.GetBytes("first part bytes\n");
        var second = Encoding.UTF8.GetBytes("second part bytes\n");

        const string pairKey = "two-parts.bin";
        var signed = await S3Fidelity.PresignedPost(ctx, s3, bucket, pairKey);
        var (status, payload) = await Send(ctx, signed, [first, second]);
        Ensure(status == 400, $"a two-file form answered {status}: {S3Fidelity.Head(payload, 300)}");
        var (code, message) = S3Fidelity.XmlCodeMessage(payload);
        Ensure(code == "InvalidArgument", $"code was {Py.Repr(code)} ({Py.Repr(message)})");
        Ensure(message == "POST requires exactly one file upload per request.", $"message was {Py.Repr(message)}");
        var absent = await Missing(s3, bucket, pairKey);
        Ensure(absent == "404", $"HeadObject on the refused key answered {Py.Repr(absent)}");

        const string singleKey = "one-part.bin";
        signed = await S3Fidelity.PresignedPost(ctx, s3, bucket, singleKey);
        (status, payload) = await Send(ctx, signed, [first]);
        Ensure(status == 204, $"a one-file form answered {status}: {S3Fidelity.Head(payload, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, singleKey);
        Ensure(stored.SequenceEqual(first), $"the one-file upload stored {Py.Repr(stored)}");

        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).ToHashSet(StringComparer.Ordinal);
        Ensure(keys.SetEquals([singleKey]), $"the bucket lists {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary><c>_send(ctx, url, *_multipart(fields, files))</c>: the signed fields, key first, then one file part per entry.</summary>
    private static Task<(int Status, byte[] Body)> Send(FidelityContext ctx, (string Url, List<KeyValuePair<string, string>> Fields) signed, byte[][] files) =>
        S3Fidelity.PostFormFiles(ctx, signed.Url, signed.Fields, files, "part", ".bin", "application/octet-stream");

    /// <summary><c>_missing(s3, bucket, key)</c>: the code HeadObject answers for an absent key; fails when the key exists.</summary>
    private static async Task<string?> Missing(IAmazonS3 s3, string bucket, string key)
    {
        var (meta, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }));
        if (error is not null)
        {
            return S3Fidelity.HeadError(error).Code;
        }

        throw Fail($"{Py.Repr(key)} exists with {Py.Repr(meta?.ContentLength)} bytes");
    }
}
