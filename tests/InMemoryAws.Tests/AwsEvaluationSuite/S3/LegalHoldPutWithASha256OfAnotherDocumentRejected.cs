// Translated from behavioral/s3/check_legal_hold_put_with_a_sha256_of_another_document_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.legal-hold-put-with-a-sha256-of-another-document-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegalHoldPutWithASha256OfAnotherDocumentRejected
{
    private const string Check = "legal-hold-put-with-a-sha256-of-another-document-rejected";
    private const string Header = "x-amz-checksum-sha256";
    private const string Accepted = "the call was expected to be refused but succeeded";
    private static readonly byte[] Decoy = "<LegalHold><Status>OFF</Status></LegalHold>"u8.ToArray();

    /// <summary><c>_swap_in_decoy_digest</c>: replaces the SDK's SHA-256 header with the digest of a different legal-hold document.</summary>
    private static void SwapInDecoyDigest(IRequest request)
    {
        Ensure(S3Fidelity.RequestHeader(request, Header) is not null, $"PutObjectLegalHold went out without a {Header} header");
        Ensure(!S3Fidelity.RequestBody(request).SequenceEqual(Decoy), "the decoy document equals the request body; pick other bytes");
        S3Fidelity.SetRequestHeader(request, Header, S3Fidelity.Sha256B64(Decoy));
    }

    /// <summary>
    /// S3 checks the SHA-256 of a PutObjectLegalHold body: a digest of another document is refused
    /// with BadDigest and places no hold, while the true digest places one that blocks a version delete.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObjectLegalHold.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.legal-hold-put-with-a-sha256-of-another-document-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var hook = new S3OperationHook<PutObjectLegalHoldRequest>(ctx);
        var s3 = hook.Client;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-lhsha-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "evidence/case-118.txt";
        var version = (await S3BucketCompare.Put(s3, bucket, key, "exhibit A, page 1"u8.ToArray())).VersionId;
        Ensure(!string.IsNullOrEmpty(version) && version != "null", $"a lock-enabled bucket gave the object VersionId {Py.Repr(version)}, expected a real version");

        Task<PutObjectLegalHoldResponse> PlaceHold() => s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            LegalHold = new ObjectLockLegalHold { Status = ObjectLockLegalHoldStatus.On },
            ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
        });

        var refused = await S3Fidelity.RefusalWithStatus(() => hook.During(SwapInDecoyDigest, PlaceHold), Accepted);
        var want = ("BadDigest", "The SHA256 you specified did not match the calculated checksum.", 400);
        Ensure(refused == want, $"a legal hold sent with another document's SHA-256 got {Py.Repr(refused)}, want {Py.Repr(want)}");

        var hold = new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = version };
        var unheld = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectLegalHoldAsync(hold), Accepted);
        var none = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration", 404);
        Ensure(unheld == none, $"after the refused write GetObjectLegalHold gave {Py.Repr(unheld)}, want {Py.Repr(none)}");

        var status = (int)(await PlaceHold()).HttpStatusCode;
        Ensure(status == 200, $"the legal hold with its true SHA-256 answered HTTP {status}, want 200");
        var placed = (await s3.GetObjectLegalHoldAsync(hold)).LegalHold?.Status?.Value;
        Ensure(placed == "ON", $"GetObjectLegalHold reads Status {Py.Repr(placed)} after the accepted write");
        var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.VersionId = version);
        Ensure(head.ObjectLockLegalHoldStatus?.Value == "ON", $"HeadObject reports ObjectLockLegalHoldStatus={Py.Repr(head.ObjectLockLegalHoldStatus?.Value)}");

        var blocked = await S3Fidelity.RefusalWithStatus(() => s3.DeleteObjectAsync(bucket, key, version), Accepted);
        var denied = ("AccessDenied", "Access Denied because object protected by object lock.", 403);
        Ensure(blocked == denied, $"deleting the held version gave {Py.Repr(blocked)}, want {Py.Repr(denied)}");
        using var read = await S3Fidelity.GetObject(s3, bucket, key, r => r.VersionId = version);
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual("exhibit A, page 1"u8), $"the held version now reads {Py.Repr(body)}");
    }
}
