// Translated from behavioral/s3/check_copy_object_lowercase_sse_algorithm_rejected_and_writes_no_copy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-lowercase-sse-algorithm-rejected-and-writes-no-copy</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectLowercaseSseAlgorithmRejectedAndWritesNoCopy
{
    private const string Check = "copy-object-lowercase-sse-algorithm-rejected-and-writes-no-copy";
    private static readonly byte[] Body = S3Fidelity.RepeatText("ledger line 0001\nledger line 0002\n", 64);

    /// <summary>
    /// CopyObject naming the SSE algorithm 'aes256' in lowercase is refused and writes no copy;
    /// the exact value 'AES256' copies the same bytes and the copy reports SSE-S3.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-lowercase-sse-algorithm-rejected-and-writes-no-copy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // boto3 sends the algorithm as written; the .NET SDK corrects "aes256" to its constant
        // "AES256", so while `asWritten` is set the hook puts the lower-case header back.
        var asWritten = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (asWritten && request.OriginalRequest is CopyObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-server-side-encryption", "aes256");
            }
        });
        var bucket = FidelityContext.UniqueName("sim2real-cpsse-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "in/ledger.txt", InputStream = new MemoryStream(Body) });

        asWritten = true;
        (string? Code, string? Message) got;
        try
        {
            got = await S3Fidelity.ErrorPair(() => s3.CopyObjectAsync(Copy(bucket, ServerSideEncryptionMethod.AES256)), "S3 accepted a request it should refuse");
        }
        finally
        {
            asWritten = false;
        }

        Ensure(got == ("InvalidArgument", "The encryption method specified is not supported"), $"CopyObject with ServerSideEncryption 'aes256' answered {S3Fidelity.Repr(got)}");
        var absent = await HeadCode(s3, bucket, "out/ledger.txt");
        Ensure(absent == "404", $"the refused copy left a destination object behind: {Py.Repr(absent)}");

        await s3.CopyObjectAsync(Copy(bucket, ServerSideEncryptionMethod.AES256));
        var head = await s3.GetObjectMetadataAsync(bucket, "out/ledger.txt");
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"the copy reports ServerSideEncryption {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        var copied = await S3Fidelity.GetBytes(s3, bucket, "out/ledger.txt");
        Ensure(SHA256.HashData(copied).SequenceEqual(SHA256.HashData(Body)), $"the copy holds {copied.Length} bytes that differ from the {Body.Length}-byte source");
    }

    private static CopyObjectRequest Copy(string bucket, ServerSideEncryptionMethod method) => new()
    {
        SourceBucket = bucket,
        SourceKey = "in/ledger.txt",
        DestinationBucket = bucket,
        DestinationKey = "out/ledger.txt",
        ServerSideEncryptionMethod = method,
    };

    private static async Task<string> HeadCode(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? "present" : S3Fidelity.HeadError(error).Code;
    }
}
