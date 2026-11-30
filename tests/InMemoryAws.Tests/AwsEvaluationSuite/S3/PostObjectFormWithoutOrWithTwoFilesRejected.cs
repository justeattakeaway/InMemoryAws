// Translated from behavioral/s3/check_post_object_form_without_or_with_two_files_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-form-without-or-with-two-files-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectFormWithoutOrWithTwoFilesRejected
{
    private const string Check = "post-object-form-without-or-with-two-files-rejected";
    private const string Key = "forms/single-file.txt";

    /// <summary>
    /// A POST Object form carries exactly one file: a validly signed form with no file part or with
    /// two is refused InvalidArgument and stores nothing, and the same form with one file is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-form-without-or-with-two-files-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // Virtual-hosted addressing names the bucket's Regional host, which a new bucket answers at once.
        var poster = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-postone-");

        var signed = await S3Fidelity.PresignedPost(ctx, poster, bucket, Key);
        var want = (400, "InvalidArgument", "POST requires exactly one file upload per request.");

        var got = Refusal(await Send(ctx, signed, []));
        Ensure(got == want, $"a form with no file part answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var code = await HeadCode(s3, bucket, Key);
        Ensure(code == "404", $"HeadObject after the file-less POST answered {Py.Repr(code)}, expected '404'");

        got = Refusal(await Send(ctx, signed, [Encoding.UTF8.GetBytes("first file"), Encoding.UTF8.GetBytes("second file")]));
        Ensure(got == want, $"a form with two file parts answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        code = await HeadCode(s3, bucket, Key);
        Ensure(code == "404", $"HeadObject after the two-file POST answered {Py.Repr(code)}, expected '404'");

        // Legal neighbour: the identical signed form with a single file part.
        var content = Encoding.UTF8.GetBytes("the only file in the form");
        var (status, body) = await Send(ctx, signed, [content]);
        Ensure(status == 204, $"the one-file form answered {status}: {S3Fidelity.Head(body, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(stored.SequenceEqual(content), $"the stored object is {Py.Repr(stored)}, expected {Py.Repr(content)}");
    }

    /// <summary><c>_send(ctx, url, fields, files)</c>: the form fields followed by one file part per entry.</summary>
    private static Task<(int Status, byte[] Body)> Send(FidelityContext ctx, (string Url, List<KeyValuePair<string, string>> Fields) signed, byte[][] files) =>
        S3Fidelity.PostFormFiles(ctx, signed.Url, signed.Fields, files, "part", ".txt", "text/plain", keyFirst: false);

    /// <summary><c>_refusal(status, body)</c>: (status, Code, Message) of an S3 XML error body.</summary>
    private static (int, string?, string?) Refusal((int Status, byte[] Body) answer)
    {
        var (code, message) = S3Fidelity.XmlCodeMessage(answer.Body);
        return (answer.Status, code, message);
    }

    /// <summary><c>_head_code(s3, bucket, key)</c>: HeadObject's error code for key; fails when the object exists.</summary>
    private static async Task<string?> HeadCode(IAmazonS3 s3, string bucket, string key)
    {
        var (found, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }));
        if (error is not null)
        {
            return S3Fidelity.HeadError(error).Code;
        }

        throw Fail($"{Py.Repr(key)} exists with {found?.ContentLength} bytes after a refused POST");
    }
}
