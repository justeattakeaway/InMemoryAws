// Translated from behavioral/iam__s3/check_resource_policy_alone_authorizes_a_principal_with_no_identity_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.resource-policy-alone-authorizes-a-principal-with-no-identity-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourcePolicyAloneAuthorizesAPrincipalWithNoIdentityPolicy
{
    private const string Check = "resource-policy-alone-authorizes-a-principal-with-no-identity-policy";

    private const string Identity = "sim2real-behav-union-identity-grant";
    private const string ListOnly = "sim2real-behav-union-list-only";
    private static readonly byte[] Body = "sim2real-union-rule-payload-0123456789"u8.ToArray();
    private static readonly List<IamTag> Mark = [new IamTag { Key = "sim2real", Value = Check }];
    private static readonly (string, string) NoPolicy = ("NoSuchBucketPolicy", "The bucket policy does not exist");

    /// <summary>
    /// Within one account identity and resource policies UNION: a user with no s3:GetObject grant reads the
    /// object because the bucket policy names it, is refused with AccessDenied once that policy is deleted
    /// (the owner still reads), and an identity-policy grant alone authorizes it again.
    /// </summary>
    [Test]
    [DisplayName("iam__s3.resource-policy-alone-authorizes-a-principal-with-no-identity-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        var bucket = FidelityContext.UniqueName("sim2real-union-");
        await CreateBucket(ctx, s3, bucket);
        ctx.OnCleanup(() => DropBucket(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(Mark) });

        var keyName = "sim2real/union/payload.bin";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = keyName, InputStream = new MemoryStream(Body) });
        ctx.OnCleanup(() => DropObject(s3, bucket, keyName));
        var objectArn = $"arn:aws:s3:::{bucket}/{keyName}";

        var user = FidelityContext.UniqueName("sim2real-union-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.Arn;

        // The ONLY identity grant the user starts with is s3:ListAllMyBuckets, whose resource
        // (arn:aws:s3:::*) cannot overlap an object, so it can never authorize GetObject. It exists as the
        // credential-health control: without it a refusal below is indistinguishable from a dead key.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = ListOnly,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:ListAllMyBuckets",
                    ["Resource"] = "arn:aws:s3:::*",
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = ListOnly }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        var asUser = ctx.S3Client(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        var ready = await Poll(
            () => Outcome(() => asUser.ListBucketsAsync(new ListBucketsRequest())),
            o => o == "OK",
            timeoutS: 240,
            intervalS: 5,
            description: "the s3:ListAllMyBuckets grant becomes effective for the minted key");
        Ensure(
            ready == "OK",
            $"the credential-health control must pass before any GetObject refusal is attributed to policy; expected 'OK', got {Py.Repr(ready)}");

        // --- Leg 1: NEITHER policy grants the object. The baseline refusal.
        var denied = ("AccessDenied", $"User: {userArn} is not authorized to perform: s3:GetObject on resource: \"{objectArn}\" because no identity-based policy allows the s3:GetObject action");
        var neither = await RejectedError(() => asUser.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = keyName }));
        Ensure(
            neither == denied,
            $"with no identity grant for s3:GetObject and no bucket policy at all, the real signed GetObject must be refused with exactly {Py.Repr(denied)}; got {Py.Repr(neither)}");

        // --- Leg 2: the BUCKET POLICY alone. No identity grant is added.
        await PutBucketPolicy(
            s3,
            bucket,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Sid"] = "ResourcePolicyOnly",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = userArn },
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = objectArn,
                }),
            },
            BudgetS(ctx, 90.0));
        ctx.OnCleanup(() => DropBucketPolicy(s3, bucket));

        var inline = new List<string>();
        await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = user }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                inline.Add(n);
            }
        }

        Ensure(
            inline.SequenceEqual([ListOnly]),
            $"the user must hold ONLY the ListAllMyBuckets policy while the bucket policy is the sole grant, or this leg proves nothing about the union; expected [{Py.Repr(ListOnly)}], the paginated ListUserPolicies reports {Py.Repr(inline)}");
        var body = await Poll(
            () => ReadBody(asUser, bucket, keyName),
            b => Py.Equal(b, Body),
            timeoutS: 240,
            intervalS: 5,
            description: "the bucket policy alone authorizes GetObject and the real bytes come back");
        Ensure(
            Py.Equal(body, Body),
            $"the bucket policy names this principal and the object, and no identity policy grants s3:GetObject, so the union rule must permit the read and return the exact bytes written: expected {Py.Repr(Body)}, got {Py.Repr(body)} -- an emulator that consults only identity policies is refused here");

        // --- Leg 3: delete ONLY the bucket policy. Nothing else moves.
        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gone = await StoredPolicyError(ctx, bucket);
        Ensure(
            gone == NoPolicy,
            $"the bucket policy must be observably gone before its removal's effect is asserted; GetBucketPolicy reported {Py.Repr(gone)}");
        var revoked = await Poll(
            () => Outcome(() => asUser.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = keyName })),
            o => o == "AccessDenied",
            timeoutS: 240,
            intervalS: 5,
            description: "deleting the bucket policy revokes the read it was the only source of");
        Ensure(
            revoked == "AccessDenied",
            $"with the bucket policy deleted the principal has no grant from either side, so the identical real signed GetObject must be refused with exactly AccessDenied; got {Py.Repr(revoked)}");
        var revokedError = await RejectedError(() => asUser.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = keyName }));
        Ensure(revokedError == denied, $"the revoked read must be refused with exactly {Py.Repr(denied)}; got {Py.Repr(revokedError)}");
        // Twin control in the same instant: the object is intact and readable by the owner, so the
        // refusal is authorization and not a vanished object.
        var ownerBody = await S3Fidelity.GetBytes(s3, bucket, keyName);
        Ensure(
            Py.Equal(ownerBody, Body),
            $"the bucket owner must still read the same bytes while the minted principal is refused, proving the object survived: expected {Py.Repr(Body)}, got {Py.Repr(ownerBody)}");

        // --- Leg 4: the OTHER arm of the union. An identity policy alone, with no bucket policy.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = Identity,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = objectArn }),
            }),
        });
        ctx.OnCleanup(() => DropUserPolicy(iam, user, Identity));
        var stillNoPolicy = await StoredPolicyError(ctx, bucket);
        Ensure(
            stillNoPolicy == NoPolicy,
            $"the bucket must still carry no resource policy while the identity policy is the sole grant, or this leg cannot distinguish the two arms; GetBucketPolicy reported {Py.Repr(stillNoPolicy)}");
        var identityBody = await Poll(
            () => ReadBody(asUser, bucket, keyName),
            b => Py.Equal(b, Body),
            timeoutS: 240,
            intervalS: 5,
            description: "an identity policy alone authorizes GetObject with no bucket policy present");
        Ensure(
            Py.Equal(identityBody, Body),
            $"the identity policy alone must authorize the read and return the exact bytes: expected {Py.Repr(Body)}, got {Py.Repr(identityBody)} -- an emulator that requires a resource policy for every object (the cross-account rule applied to a same-account request) is refused here");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// `"OK"` on success, else the AWS error code. `"OK"` is a truthy sentinel no AWS error code can equal,
    /// and every caller either feeds it to `_poll` (which RAISES on timeout, so a target that never
    /// converges cannot pass) or asserts it against an exact expected value. Refusals asserted WITHOUT a
    /// preceding poll go through `_rejected_error`, which raises on an unexpected success.
    /// </summary>
    private static async Task<string> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode ?? "NO_ERROR_CODE";
        }

        return "OK";
    }

    /// <summary>
    /// `(code, message)` of a call real AWS MUST refuse; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> RejectedError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded retry with a deadline. RAISES on timeout -- never returns its last value on failure. An IAM
    /// policy write reaching the S3 authorizer is genuinely asynchronous: the two services keep separate
    /// replicas and neither reports the propagation as done.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} did not happen within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// The object's bytes, or the error code as a bytes-incompatible marker for the poll predicate. The
    /// predicate demands equality with the written payload, so an error can never satisfy it and the poll's
    /// timeout RAISES -- an error is never mistaken for a body.
    /// </summary>
    private static async Task<object> ReadBody(AmazonS3Client client, string bucket, string keyName)
    {
        try
        {
            return await S3Fidelity.GetBytes(client, bucket, keyName);
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode ?? "NO_ERROR_CODE";
        }
    }

    /// <summary>
    /// Create the bucket in the runner's region. The region fork is required by the S3 API itself --
    /// CreateBucket refuses a CreateBucketConfiguration naming us-east-1 and requires one everywhere else
    /// -- and BOTH arms create the bucket, so no assertion is guarded by it.
    /// </summary>
    private static async Task CreateBucket(FidelityContext ctx, AmazonS3Client s3, string bucket)
    {
        if (ctx.Region == "us-east-1")
        {
            await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket });
        }
        else
        {
            await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket, BucketRegionName = ctx.Region });
        }
    }

    /// <summary>
    /// Attach the bucket policy, retrying only the just-created-principal race. S3 validates the Principal
    /// against IAM and answers MalformedPolicy ("Invalid principal in policy") until a freshly created user
    /// has propagated. That single code is retried; anything else raises immediately, and a timeout raises
    /// rather than proceeding.
    /// </summary>
    private static async Task PutBucketPolicy(AmazonS3Client s3, string bucket, JsonNode? document, double timeoutS = 90, int intervalS = 3)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var body = Dumps(document);
        string? last = null;

        while (true)
        {
            try
            {
                await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = body });
                return;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;

                if (last != "MalformedPolicy")
                {
                    throw;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"PutBucketPolicy naming the freshly created principal never stopped reporting {Py.Repr(last)} within {timeoutS}s",
                        exc);
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }

    /// <summary>
    /// Teardown-only: the body deletes the policy itself, so tolerate it already being gone.
    /// </summary>
    private static async Task DropBucketPolicy(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode is not ("NoSuchBucketPolicy" or "NoSuchBucket"))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Teardown-only: tolerate the inline policy already being absent. Scoped to this one name.
    /// </summary>
    private static async Task DropUserPolicy(AmazonIdentityManagementServiceClient iam, string user, string policyName)
    {
        try
        {
            await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = policyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Teardown-only, scoped to the ONE key this check wrote -- never a prefix sweep.
    /// </summary>
    private static async Task DropObject(AmazonS3Client s3, string bucket, string keyName)
    {
        try
        {
            await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = keyName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Teardown-only: delete the bucket this check created, tolerating it already being gone.
    /// </summary>
    private static async Task DropBucket(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }

    /// <summary>`_rejected_error(lambda: s3.get_bucket_policy(...))`, off the wire: the .NET SDK answers it as an empty success.</summary>
    private static async Task<(string, string)> StoredPolicyError(FidelityContext ctx, string bucket)
    {
        var error = await S3Fidelity.RawError(ctx, "GET", $"/{bucket}?policy", "real AWS refuses this call, but it SUCCEEDED");
        return (error.Code ?? "", error.Message ?? "");
    }
}
