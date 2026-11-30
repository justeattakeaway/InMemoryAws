// Translated from behavioral/s3/check_directory_bucket_acl_and_object_writer_ownership_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-acl-and-object-writer-ownership-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketAclAndObjectWriterOwnershipRejected
{
    private const string Check = "directory-bucket-acl-and-object-writer-ownership-rejected";

    /// <summary>
    /// A directory bucket refuses a bucket ACL and refuses ObjectWriter ownership, so ACLs stay off,
    /// while a general purpose bucket takes the same canned ACL and the directory bucket keeps serving.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-acl-and-object-writer-ownership-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ctl = ctx.S3Control;
        var s3 = ctx.S3;

        var plain = await S3Fidelity.GeneralPurposeBucket(ctx, s3, "sim2real-gpacl-", Check);

        // Positive control: a general purpose bucket turns ACLs on, then takes the canned private ACL.
        await s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
        {
            BucketName = plain,
            OwnershipControls = new OwnershipControls { Rules = [new OwnershipControlsRule { ObjectOwnership = ObjectOwnership.ObjectWriter }] },
        });
        var owned = (await s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = plain })).OwnershipControls.Rules;
        Ensure(
            owned.Select(r => r.ObjectOwnership?.Value).SequenceEqual(["ObjectWriter"]),
            $"general purpose ownership {Py.Repr(owned.Select(r => r.ObjectOwnership?.Value).ToList())}");
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = plain, ACL = S3CannedACL.Private });
        var grants = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = plain })).Grants ?? [];
        Ensure(
            grants.Select(g => g.Permission?.Value).SequenceEqual(["FULL_CONTROL"]),
            $"general purpose bucket grants after a private ACL: {S3Fidelity.Describe(grants)}");

        var (directory, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dbacl-");

        const string unsupported = "The information you provided implies functionality that is not implemented.";
        var (code, message) = await S3Fidelity.ClientError(
            () => ctl.PutBucketAclAsync(new PutBucketAclRequest { BucketName = directory, ACL = S3CannedACL.Private }),
            "the call was expected to be refused but returned a success");
        Ensure(code == "NotImplemented", $"PutBucketAcl on a directory bucket answered {Py.Repr(code)}");
        Ensure(message == unsupported, $"PutBucketAcl on a directory bucket said {Py.Repr(message)}");

        (code, message) = await S3Fidelity.ClientError(
            () => ctl.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
            {
                BucketName = directory,
                OwnershipControls = new OwnershipControls { Rules = [new OwnershipControlsRule { ObjectOwnership = ObjectOwnership.ObjectWriter }] },
            }),
            "the call was expected to be refused but returned a success");
        Ensure(code == "NotImplemented", $"PutBucketOwnershipControls ObjectWriter on a directory bucket answered {Py.Repr(code)}");
        Ensure(message == unsupported, $"PutBucketOwnershipControls ObjectWriter on a directory bucket said {Py.Repr(message)}");

        // The refused calls left the directory bucket working: an object written now reads back.
        var body = System.Text.Encoding.UTF8.GetBytes($"{Check} payload");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "probe.txt", InputStream = new MemoryStream(body) });
        var got = await S3Fidelity.GetBytes(s3, directory, "probe.txt");
        Ensure(got.SequenceEqual(body), $"directory bucket object read back {Py.Repr(got)}, expected {Py.Repr(body)}");
    }
}
