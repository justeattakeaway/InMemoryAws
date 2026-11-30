// Translated from behavioral/s3/check_create_session_kms_override_on_sse_s3_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-session-kms-override-on-sse-s3-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateSessionKmsOverrideOnSseS3DirectoryBucketRejected
{
    /// <summary>
    /// A directory bucket is placed in one Availability Zone, named by its AZ ID; these are the zone IDs
    /// that serve directory buckets in each Region, so the literals are Region data, not a pinned Region.
    /// </summary>
    private static readonly Dictionary<string, string[]> DirectoryZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private static readonly (string, string) KmsOverSseS3 = (
        "InvalidRequest",
        "Default Server Side Encryption of Bucket does not specify KMS but request header specifies KMS.");

    /// <summary>
    /// CreateSession on an SSE-S3 directory bucket refuses an SSE-KMS override with InvalidRequest,
    /// while the matching AES256 session is granted and objects keep the bucket's SSE-S3 default.
    /// </summary>
    [Test]
    [DisplayName("s3.create-session-kms-override-on-sse-s3-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var data = ctx.S3;
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(
            ctx, control, FidelityContext.UniqueName("sim2real-csk-").ToLowerInvariant().TrimEnd('-'), DirectoryZones.GetValueOrDefault(ctx.Region, []));

        var algorithms = (await S3Fidelity.DefaultEncryptionRules(control, bucket)).Select(r => r.Algorithm).ToList();
        Ensure(algorithms.SequenceEqual(["AES256"]), $"a new directory bucket's default encryption read {Py.Repr(algorithms)}");

        // The legal neighbour: naming the bucket's own default algorithm is accepted.
        var matching = await data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AES256 });
        Ensure(matching.ServerSideEncryption?.Value == "AES256", $"an AES256 session reported ServerSideEncryption {Py.Repr(matching.ServerSideEncryption?.Value)}");

        var got = await S3Fidelity.ClientError(
            () => data.CreateSessionAsync(new CreateSessionRequest { BucketName = bucket, ServerSideEncryption = ServerSideEncryptionMethod.AWSKMS }),
            "the request was expected to be refused but succeeded");
        Ensure(got == KmsOverSseS3, $"an SSE-KMS session on an SSE-S3 bucket answered {S3Fidelity.Repr(got)}");

        var afterAlgorithms = (await S3Fidelity.DefaultEncryptionRules(control, bucket)).Select(r => r.Algorithm).ToList();
        Ensure(afterAlgorithms.SequenceEqual(["AES256"]), $"the refused session changed the bucket default to {Py.Repr(afterAlgorithms)}");

        const string key = "ledger/entry.txt";
        var body = "zonal entry written under the bucket default"u8.ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        var head = await data.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"an object written after the refusal is stored with {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        var read = await S3Fidelity.GetBytes(data, bucket, key);
        Ensure(read.SequenceEqual(body), $"the object read back {Py.Repr(read)}, expected {Py.Repr(body)}");
    }
}
