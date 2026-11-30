// Translated from behavioral/s3/check_ownership_controls_lowercase_value_rejected_and_object_writer_acls_still_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.ownership-controls-lowercase-value-rejected-and-object-writer-acls-still-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class OwnershipControlsLowercaseValueRejectedAndObjectWriterAclsStillAccepted
{
    private const string Check = "ownership-controls-lowercase-value-rejected-and-object-writer-acls-still-accepted";

    /// <summary>
    /// PutBucketOwnershipControls refuses 'bucketownerenforced' as MalformedXML and leaves the bucket on
    /// ObjectWriter, still accepting a READ grant on PutObject; the exact 'BucketOwnerEnforced' then
    /// refuses that upload.
    /// </summary>
    [Test]
    [DisplayName("s3.ownership-controls-lowercase-value-rejected-and-object-writer-acls-still-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-ocase-");
        await s3.PutBucketAsync(new PutBucketRequest
        {
            BucketName = bucket,
            UseClientRegion = false,
            ObjectOwnership = ObjectOwnership.ObjectWriter,
            PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) },
        });
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await AwaitOwnership(s3, bucket, "ObjectWriter");

        // A grant of READ alone is an ACL that is not equivalent to bucket-owner-full-control.
        var ownerId = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        List<S3Grant> ReadOnly() => [S3Fidelity.UserGrant(ownerId, S3Permission.READ)];
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "a.txt", ContentBody = "alpha", Grants = ReadOnly() });

        // The .NET SDK sends an ObjectOwnership value in its canonical case, so the lowercase value boto3
        // sends as given goes over raw HTTP.
        var refused = await S3Fidelity.RawError(
            ctx,
            "PUT",
            $"{bucket}?ownershipControls",
            "the call was expected to be refused but succeeded",
            "<OwnershipControls xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Rule><ObjectOwnership>bucketownerenforced</ObjectOwnership></Rule></OwnershipControls>");
        var got = (refused.Code, refused.Message);
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"ObjectOwnership 'bucketownerenforced' answered {S3Fidelity.Repr(got)}");
        Ensure(
            (await S3Fidelity.OwnershipRules(s3, bucket)).SequenceEqual(["ObjectWriter"]),
            $"the refused put changed the ownership rules to {Py.Repr(await S3Fidelity.OwnershipRules(s3, bucket))}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "b.txt", ContentBody = "bravo", Grants = ReadOnly() });
        var grants = await S3Fidelity.ObjectGrants(s3, bucket, "b.txt");
        Ensure(
            grants.Select(g => g.Permission?.Value).SequenceEqual(["READ"]),
            $"an ACL'd upload under ObjectWriter carries grants {S3Fidelity.Describe(grants)}");

        await S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerEnforced");
        await AwaitOwnership(s3, bucket, "BucketOwnerEnforced");
        var blocked = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "c.txt", ContentBody = "charlie", Grants = ReadOnly() }),
            "the call was expected to be refused but succeeded");
        Ensure(
            blocked == ("AccessControlListNotSupported", "The bucket does not allow ACLs"),
            $"an ACL'd upload under BucketOwnerEnforced answered {S3Fidelity.Repr(blocked)}");
        var missing = await S3Fidelity.HeadError(s3, bucket, "c.txt", "the call was expected to be refused but succeeded");
        Ensure(missing.Code == "404", $"the refused upload left an object: {S3Fidelity.Repr(missing)}");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "c.txt", ContentBody = "charlie" });
        var body = await S3Fidelity.GetBytes(s3, bucket, "c.txt");
        Ensure(body.SequenceEqual("charlie"u8.ToArray()), $"the upload without an ACL reads back {Py.Repr(body)}");
    }

    /// <summary><c>_await_ownership(s3, bucket, want)</c>: polls the ownership rules until they read <c>[want]</c>, for 60 seconds.</summary>
    private static Task AwaitOwnership(IAmazonS3 s3, string bucket, string want) =>
        S3Fidelity.PollUntil(
            () => S3Fidelity.OwnershipRules(s3, bucket),
            seen => seen.SequenceEqual([want]),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(2),
            seen => $"ownership rules read {Py.Repr(seen)}, expected [{Py.Repr(want)}]");
}
