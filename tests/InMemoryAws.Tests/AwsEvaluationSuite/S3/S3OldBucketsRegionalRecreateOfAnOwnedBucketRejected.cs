// Translated from behavioral/s3/check_s3_old_buckets_regional_recreate_of_an_owned_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-regional-recreate-of-an-owned-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsRegionalRecreateOfAnOwnedBucketRejected
{
    private const string AlreadyOwnedMessage = "Your previous request to create the named bucket succeeded and you already own it.";

    /// <summary>
    /// Outside us-east-1, CreateBucket on a name the caller already owns is rejected
    /// BucketAlreadyOwnedByYou/409 without moving the owned bucket's CreationDate or count, and the
    /// identical call succeeds once that bucket is actually gone — pairing the us-east-1 sibling's 200.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-regional-recreate-of-an-owned-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var s3 = ctx.S3Client(region);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-rr-", region);
        var first = (await Poll(() => Dates(s3, name), d => d.ContainsKey(name), timeoutS: 60.0, description: $"{name} lists"))[name];

        var (code, status, message) = await S3Fidelity.BotoError(() => Create(s3, name, region));
        Ensure(
            (code, status) == ("BucketAlreadyOwnedByYou", 409),
            $"re-creating an owned bucket in {region} must be rejected BucketAlreadyOwnedByYou/409; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(message == AlreadyOwnedMessage, $"unexpected rejection message: {Py.Repr(message)}");

        var after = await Dates(s3, name);
        Ensure(after.Keys.SequenceEqual([name]), $"the account must still list {Py.Repr(name)} exactly once; got {Py.Repr(after.Keys.ToList())}");
        Ensure(
            after[name] == first,
            $"a rejected re-create must not reset {Py.Repr(name)}'s CreationDate: {Iso(first)} -> {Iso(after[name])}");
        var head = (await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name })).BucketRegion;
        Ensure(head == region, $"the positive control: the original bucket must still answer HeadBucket in {Py.Repr(region)}; got {Py.Repr(head)}");

        // Restore leg: once the owned bucket is actually gone, the identical create succeeds — proving
        // the rejection was "you already own this name", not a blanket ban on a second create.
        await s3.DeleteBucketAsync(name);
        var (goneCode, goneStatus, _) = await S3Fidelity.BotoError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name }));
        Ensure(
            (goneCode, goneStatus) == ("404", 404),
            $"head_bucket of the deleted bucket {Py.Repr(name)} must 404; got {Py.Repr(goneCode)}/{Py.Repr(goneStatus)}");
        await Create(s3, name, region);
    }
}
