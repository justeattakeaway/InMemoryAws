// Translated from behavioral/s3/check_replica_of_a_legal_hold_object_keeps_the_hold_under_a_get_wildcard_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replica-of-a-legal-hold-object-keeps-the-hold-under-a-get-wildcard-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicaOfALegalHoldObjectKeepsTheHoldUnderAGetWildcardRole
{
    private const string Check = "replica-of-a-legal-hold-object-keeps-the-hold-under-a-get-wildcard-role";

    private static readonly byte[] Body = "quarterly ledger, sealed for review\n"u8.ToArray();
    private static readonly HashSet<string> Settled = new HashSet<string> { "COMPLETED", "FAILED", "REPLICA" };

    /// <summary>
    /// Replicating from an Object Lock bucket through a role granted s3:Get* on the source copies a
    /// legal-hold object to the destination with the same version id and the hold ON. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-managing.html Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/setting-repl-config-perm-overview.html
    /// </summary>
    [Test]
    [DisplayName("s3.replica-of-a-legal-hold-object-keeps-the-hold-under-a-get-wildcard-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var source = FidelityContext.UniqueName("sim2real-lhsrc-");
        var target = FidelityContext.UniqueName("sim2real-lhdst-");

        var role = FidelityContext.UniqueName("sim2real-lhrepl-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                },
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = "sts:AssumeRole",
                }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        var policy = "replicate-locked-objects";
        ctx.OnCleanup(() => DropRole(iam, role, policy));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = policy,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:Get*", "s3:ListBucket"),
                        ["Resource"] = new JsonArray($"arn:aws:s3:::{source}", $"arn:aws:s3:::{source}/*"),
                    },
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:ReplicateObject", "s3:ReplicateDelete", "s3:ReplicateTags"),
                        ["Resource"] = $"arn:aws:s3:::{target}/*",
                    }),
            }),
        });

        foreach (var bucket in new[] { source, target })
        {
            await LockedBucket(ctx, s3, bucket);
            ctx.OnCleanup(() => SettleThenEmpty(s3, bucket, 45.0));
            await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
            {
                BucketName = bucket,
                TagSet = [new S3Tag { Key = "sim2real", Value = Check }],
            });
        }

        await RoleUsable(ctx, sts, roleArn, source);
        await s3.PutBucketReplicationAsync(new PutBucketReplicationRequest
        {
            BucketName = source,
            Configuration = new ReplicationConfiguration
            {
                Role = roleArn,
                Rules = [S3Fidelity.Rule("all-objects", 1, "", $"arn:aws:s3:::{target}")],
            },
        });
        ctx.OnCleanup(() => DropReplication(s3, source));

        var key = "sealed/ledger.txt";
        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = source,
            Key = key,
            InputStream = new MemoryStream(Body),
            ObjectLockLegalHoldStatus = "ON",
            ChecksumAlgorithm = "SHA256",
        });
        var version = put.VersionId;

        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 240.0);

        string? status;
        while (true)
        {
            status = (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = source, Key = key, VersionId = version })).ReplicationStatus?.Value;

            if (status is "COMPLETED" or "FAILED" || FidelityTime.Monotonic() > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(status == "COMPLETED", $"the source version's ReplicationStatus settled at {Py.Repr(status)}");

        var replica = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = target, Key = key });
        Ensure(
            replica.ReplicationStatus?.Value == "REPLICA",
            $"the destination copy reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
        Ensure(replica.VersionId == version, "the replica's version id differs from the source's");
        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = target, Key = key, VersionId = version })).LegalHold;
        Ensure(Py.Equal(hold, new ObjectLockLegalHold { Status = "ON" }), $"the replica's legal hold reads {Py.Repr(hold)}");
        Ensure(
            replica.ObjectLockLegalHoldStatus?.Value == "ON",
            $"HeadObject on the replica reports legal hold {Py.Repr(replica.ObjectLockLegalHoldStatus?.Value)}");
        var body = await S3Fidelity.ReadBody(await s3.GetObjectAsync(new GetObjectRequest { BucketName = target, Key = key, VersionId = version }));
        Ensure(Py.Equal(body, Body), $"the replica's body is {Py.Repr(body.Take(60).ToArray())}");
    }

    /// <summary>
    /// `want` seconds, held under what the runner still allows, never below `floor`.
    /// </summary>
    private static double WaitS(FidelityContext ctx, double want, double floor = 15.0)
    {
        double? left = ctx.TimeLeftSeconds;

        if (left is null)
        {
            return want;
        }

        return Math.Max(floor, Math.Min(want, left!.Value - 30.0));
    }

    private static async Task LockedBucket(FidelityContext ctx, AmazonS3Client s3, string name)
    {
        var paramsValue = new PutBucketRequest { BucketName = name, ObjectLockEnabledForBucket = true };
        // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
    }

    /// <summary>
    /// Wait out any version still replicating, lift each legal hold, delete every version and the bucket; a
    /// replica landing late is emptied again within `budget_s`.
    /// </summary>
    private static async Task SettleThenEmpty(AmazonS3Client s3, string bucket, double budgetS)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        foreach (var attempt in Enumerable.Range(0, 8))
        {
            try
            {
                var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);

                foreach (var v in versions)
                {
                    while (true)
                    {
                        var status = (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
                        {
                            BucketName = bucket,
                            Key = v.Key,
                            VersionId = v.VersionId,
                        })).ReplicationStatus?.Value;

                        if (status is null || Settled.Contains(status) || FidelityTime.Monotonic() > deadline)
                        {
                            break;
                        }

                        await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                    }

                    await s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
                    {
                        BucketName = bucket,
                        Key = v.Key,
                        VersionId = v.VersionId,
                        LegalHold = new ObjectLockLegalHold { Status = "OFF" },
                    });
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = v.Key, VersionId = v.VersionId });
                }

                foreach (var m in markers)
                {
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = m.Key, VersionId = m.VersionId });
                }

                await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "NoSuchBucket")
                {
                    return;
                }

                if (exc.ErrorCode != "BucketNotEmpty" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail($"bucket still not empty after 8 rounds of emptying: {bucket}");
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string role, string policy)
    {
        foreach (var undo in new Func<Task>[]
        {
            async () => await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy }),
            async () => await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }),
        })
        {
            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }
    }

    private static async Task DropReplication(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = bucket });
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
    /// Block until the role can be assumed and its s3:Get* grant answers on the source bucket, so the first
    /// replication never runs on a role IAM has not yet propagated.
    /// </summary>
    private static async Task RoleUsable(FidelityContext ctx, AmazonSecurityTokenServiceClient sts, string roleArn, string source)
    {
        var deadline = FidelityTime.Monotonic() + WaitS(ctx, 120.0);
        string? last = null;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                var creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "readiness" })).Credentials;
                var asRole = ctx.S3Client(credentials: creds);
                await asRole.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = source });
                return;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;

                if (last is not ("AccessDenied" or "InvalidAccessKeyId" or "InvalidClientTokenId"))
                {
                    throw;
                }
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 15)));
        }

        throw Fail($"the replication role never became usable; last answer {Py.Repr(last)}");
    }
}
