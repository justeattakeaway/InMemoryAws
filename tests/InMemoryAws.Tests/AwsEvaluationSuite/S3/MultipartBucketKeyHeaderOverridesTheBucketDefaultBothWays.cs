// Translated from behavioral/s3/check_multipart_bucket_key_header_overrides_the_bucket_default_both_ways.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-bucket-key-header-overrides-the-bucket-default-both-ways</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartBucketKeyHeaderOverridesTheBucketDefaultBothWays
{
    /// <summary>
    /// A multipart upload's bucket-key header turns the S3 Bucket Key on or off for that object
    /// against the bucket default either way; without it the object takes the default in force.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-bucket-key-header-overrides-the-bucket-default-both-ways")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // kms:CreateKey only to name the key in S3 requests: the cloud models no KMS.
        var keyArn = S3Fidelity.KmsKeyArn(ctx);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "multipart-bucket-key", "sim2real-mpu-bk-");
        var bodies = new[] { "inherit-off", "header-on", "header-off", "inherit-on" }
            .ToDictionary(name => name, name => S3Fidelity.RepeatText($"{name} payload for the bucket key\n", 64));

        // Default: SSE-KMS under the check's key with the bucket key OFF.
        await SetDefault(false);
        var inheritOff = await Upload("inherit-off", null);
        var headerOn = await Upload("header-on", true);
        // A header-on upload under default OFF leaves the default OFF.
        await AssertDefault(false);
        // Default flipped to bucket key ON.
        await SetDefault(true);
        var headerOff = await Upload("header-off", false);
        var inheritOn = await Upload("inherit-on", null);
        // A header-off upload under default ON leaves the default ON.
        await AssertDefault(true);

        // The header on CreateMultipartUpload is what each response of the upload reports.
        foreach (var (name, resp, want) in new[] { ("header-on", headerOn, (bool?)true), ("inherit-on", inheritOn, true) })
        {
            Ensure(
                resp.SequenceEqual([want, want, want]),
                $"{name}: BucketKeyEnabled on create/part/complete was {Py.Repr(resp)}, expected {Py.Repr(want)} on each");
        }

        foreach (var (name, resp) in new[] { ("inherit-off", inheritOff), ("header-off", headerOff) })
        {
            Ensure(
                resp.All(v => v is null),
                $"{name}: an upload without a bucket key must omit BucketKeyEnabled, got {Py.Repr(resp)}");
        }

        // Independent read of each stored object: algorithm, key and bucket key.
        var expected = new Dictionary<string, (string, string, bool?)>
        {
            ["inherit-off"] = ("aws:kms", keyArn, null),
            ["header-on"] = ("aws:kms", keyArn, true),
            ["header-off"] = ("aws:kms", keyArn, null),
            ["inherit-on"] = ("aws:kms", keyArn, true),
        };
        foreach (var (name, want) in expected)
        {
            var head = await s3.GetObjectMetadataAsync(bucket, name);
            var got = (head.ServerSideEncryptionMethod?.Value, head.ServerSideEncryptionKeyManagementServiceKeyId, head.BucketKeyEnabled);
            Ensure(
                got.Item1 == want.Item1 && got.BucketKeyEnabled == want.Item3,
                $"{name}: HeadObject reported SSE {Py.Repr(got.Item1)} and BucketKeyEnabled {Py.Repr(got.BucketKeyEnabled)}, expected {Py.Repr(want.Item1)} and {Py.Repr(want.Item3)}");
            Ensure(got.ServerSideEncryptionKeyManagementServiceKeyId == want.Item2, $"{name}: HeadObject named a different KMS key than the check's own");
        }

        // Every object decrypts to exactly the bytes uploaded.
        foreach (var (name, body) in bodies)
        {
            using var got = await s3.GetObjectAsync(bucket, name);
            var data = await S3Fidelity.ReadBody(got);
            Ensure(
                SHA256.HashData(data).AsSpan().SequenceEqual(SHA256.HashData(body)),
                $"{name}: GetObject returned {data.Length} bytes that differ from the {body.Length} uploaded");
            Ensure(
                got.BucketKeyEnabled == expected[name].Item3,
                $"{name}: GetObject reported BucketKeyEnabled {Py.Repr(got.BucketKeyEnabled)}, expected {Py.Repr(expected[name].Item3)}");
        }

        Task SetDefault(bool bucketKey) => s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault
                        {
                            ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AWSKMS,
                            ServerSideEncryptionKeyManagementServiceKeyId = keyArn,
                        },
                        BucketKeyEnabled = bucketKey,
                    },
                ],
            },
        });

        // The bucket's default rule reads back unchanged by the object-level headers sent under it.
        async Task AssertDefault(bool bucketKey)
        {
            var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
            Ensure(rules.Count == 1, $"the bucket default holds {rules.Count} rules, expected 1");
            var byDefault = rules[0].ServerSideEncryptionByDefault;
            Ensure(
                byDefault?.ServerSideEncryptionAlgorithm?.Value == "aws:kms",
                $"the bucket default algorithm reads back {Py.Repr(byDefault?.ServerSideEncryptionAlgorithm?.Value)}, expected 'aws:kms'");
            Ensure(byDefault?.ServerSideEncryptionKeyManagementServiceKeyId == keyArn, "the bucket default names a different KMS key than the one PutBucketEncryption set");
            Ensure(
                rules[0].BucketKeyEnabled == bucketKey,
                $"the bucket default BucketKeyEnabled reads back {Py.Repr(rules[0].BucketKeyEnabled)}, expected {Py.Repr(bucketKey)}");
        }

        // One multipart upload of the body in a single part; returns BucketKeyEnabled of the three responses.
        async Task<List<bool?>> Upload(string key, bool? bucketKey)
        {
            var request = new InitiateMultipartUploadRequest { BucketName = bucket, Key = key };
            if (bucketKey is { } enabled)
            {
                request.ServerSideEncryptionMethod = ServerSideEncryptionMethod.AWSKMS;
                request.ServerSideEncryptionKeyManagementServiceKeyId = keyArn;
                request.BucketKeyEnabled = enabled;
            }

            var started = await s3.InitiateMultipartUploadAsync(request);
            var part = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = started.UploadId,
                PartNumber = 1,
                InputStream = new MemoryStream(bodies[key]),
            });
            var done = await S3Fidelity.Complete(s3, bucket, key, started.UploadId, S3Fidelity.Part(1, part.ETag));
            return [started.BucketKeyEnabled, part.BucketKeyEnabled, done.BucketKeyEnabled];
        }
    }
}
