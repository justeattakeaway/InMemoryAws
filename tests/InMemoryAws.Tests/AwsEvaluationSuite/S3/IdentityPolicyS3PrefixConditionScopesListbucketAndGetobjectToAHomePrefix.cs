// Translated from behavioral/s3/check_identity_policy_s3_prefix_condition_scopes_listbucket_and_getobject_to_a_home_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.identity-policy-s3-prefix-condition-scopes-listbucket-and-getobject-to-a-home-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class IdentityPolicyS3PrefixConditionScopesListbucketAndGetobjectToAHomePrefix
{
    private const string Check = "identity-policy-s3-prefix-condition-scopes-listbucket-and-getobject-to-a-home-prefix";

    /// <summary>
    /// An identity policy scoping s3:ListBucket to a home prefix via an s3:prefix condition lets the caller
    /// list that prefix, refuses ListObjectsV2 for another prefix or none, refuses GetObject outside it,
    /// and leaves the session usable for its own key.
    /// </summary>
    [Test]
    [DisplayName("s3.identity-policy-s3-prefix-condition-scopes-listbucket-and-getobject-to-a-home-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var bucket = await NewBucket(ctx, s3);

        var homeUser = FidelityContext.UniqueName("sim2real-u");
        var ownPrefix = $"home/{homeUser}/";
        var otherPrefix = "home/some-other-user/";
        var ownKey = ownPrefix + "doc.txt";
        var otherKey = otherPrefix + "doc.txt";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = ownKey,
            InputStream = new MemoryStream("own-home-data"u8.ToArray()),
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = otherKey,
            InputStream = new MemoryStream("other-home-data"u8.ToArray()),
        });

        var (roleArn, roleName) = await CreateAssumableRole(
            ctx,
            iam,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "s3:ListBucket",
                        ["Resource"] = $"arn:aws:s3:::{bucket}",
                        ["Condition"] = new JsonObject
                        {
                            ["StringLike"] = new JsonObject { ["s3:prefix"] = new JsonArray((JsonNode?)$"{ownPrefix}*") },
                        },
                    },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = $"arn:aws:s3:::{bucket}/{ownPrefix}*" }),
            });

        var sessionName = FidelityContext.UniqueName("sess-");
        var scoped = await AssumeRoleClient(ctx, roleArn, sessionName);

        // --- Beat 1: positive control. The caller's own prefix lists, and the listing names exactly
        // the one key that lives under it.
        var ownListing = await AccessDeniedRetry(() => scoped.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = bucket,
            Prefix = ownPrefix,
        }));
        HashSet<string> ownListed = (ownListing.S3Objects ?? []).Select(o => o.Key).ToHashSet();
        Ensure(
            ownListed.SetEquals([ownKey]),
            $"ListObjectsV2(Prefix={Py.Repr(ownPrefix)}) under the s3:prefix-scoped policy returned {Py.Repr(ownListed.Order(StringComparer.Ordinal).ToList())}; expected exactly {Py.Repr(new List<string>
            {
                ownKey,
            })}");

        var deniedResource = $"\"arn:aws:s3:::{bucket}\"";
        var expectedListDenied = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{sessionName} is not authorized to perform: s3:ListBucket on resource: {deniedResource} because no identity-based policy allows the s3:ListBucket action";

        // --- Beat 2: ask for a prefix the condition does not admit (s3:prefix is the request value).
        var (code, message) = await ClientError(() => scoped.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = bucket,
            Prefix = otherPrefix,
        }));
        Ensure(
            code == "AccessDenied",
            $"ListObjectsV2(Prefix={Py.Repr(otherPrefix)}) against a policy pinned to s3:prefix={Py.Repr(ownPrefix)}* was answered {Py.Repr(code)}; expected AccessDenied");
        Ensure(message == expectedListDenied, $"expected message {Py.Repr(expectedListDenied)}, got {Py.Repr(message)}");

        // --- Beat 3: break the SAME thing a different way — omit Prefix entirely. The request's
        // s3:prefix condition value is then the empty string, which the policy's StringLike does not
        // match either.
        (code, message) = await ClientError(() => scoped.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(
            code == "AccessDenied",
            $"ListObjectsV2 with no Prefix against a policy requiring s3:prefix={Py.Repr(ownPrefix)}* was answered {Py.Repr(code)}; expected AccessDenied");
        Ensure(message == expectedListDenied, $"expected message {Py.Repr(expectedListDenied)}, got {Py.Repr(message)}");

        // --- Beat 4: GetObject on a key outside the prefix is refused by the second statement's
        // Resource ARN, independent of the ListBucket condition above.
        var expectedGetDenied = $"User: arn:aws:sts::{ctx.Account}:assumed-role/{roleName}/{sessionName} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{otherKey}\" because no identity-based policy allows the s3:GetObject action";
        (code, message) = await ClientError(() => scoped.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = otherKey }));
        Ensure(
            code == "AccessDenied",
            $"GetObject({Py.Repr(otherKey)}) outside the own-prefix policy was answered {Py.Repr(code)}; expected AccessDenied");
        Ensure(message == expectedGetDenied, $"expected message {Py.Repr(expectedGetDenied)}, got {Py.Repr(message)}");

        // --- Beat 5: restore. GetObject on the caller's own key still succeeds after the three
        // refusals, proving the role's session was never invalidated by them.
        var ownBody = await S3Fidelity.GetBytes(scoped, bucket, ownKey);
        Ensure(
            Py.Equal(ownBody, "own-home-data"u8.ToArray()),
            $"GetObject({Py.Repr(ownKey)}) returned {Py.Repr(ownBody)} after three refusals; expected b'own-home-data' \u2014 the role session should still be usable for its own prefix");
    }

    /// <summary>
    /// Empty a bucket (objects + versions + delete markers) then delete it; TEARDOWN ONLY.
    /// </summary>
    private static async Task DeleteBucket(AmazonS3Client client, string bucket)
    {
        await S3Fidelity.EmptyAndDelete(client, bucket);
    }

    /// <summary>
    /// Create a uniquely-named, tagged bucket; register empty+delete teardown; return its name.
    /// </summary>
    private static async Task<string> NewBucket(FidelityContext ctx, AmazonS3Client s3)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-bkt-");
        var paramsValue = new PutBucketRequest { BucketName = name };
        // us-east-1 rejects an explicit LocationConstraint naming itself; every other region needs one.
        if (ctx.Region != "us-east-1")
        {
            paramsValue.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(paramsValue);
        ctx.OnCleanup(() => DeleteBucket(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new S3Tag { Key = "sim2real:managed", Value = "true" }, new S3Tag { Key = "sim2real:check", Value = Check }],
        });
        return name;
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        finally
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
    }

    /// <summary>
    /// Create an IAM role trusted by this account's root with an inline permission policy. Returns the role
    /// ARN and name; teardown is registered.
    /// </summary>
    private static async Task<(string, string)> CreateAssumableRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? permissionPolicy)
    {
        var accountId = ctx.Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var resp = await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:check", Value = Check }],
        });
        var roleArn = resp.Role.Arn;
        var policyName = $"{roleName}-perms";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
            PolicyDocument = Dumps(permissionPolicy),
        });
        ctx.OnCleanup(() => DeleteRole(iam, roleName, policyName));
        return (roleArn, roleName);
    }

    /// <summary>
    /// AssumeRole as `session_name` (retrying while IAM propagates) and return a `service` client from the
    /// temp credentials. Verifies the credentials with a throwaway STS GetCallerIdentity first so a
    /// subsequent call doesn't fail with a transient InvalidClientTokenId.
    /// </summary>
    private static async Task<AmazonS3Client> AssumeRoleClient(FidelityContext ctx, string roleArn, string sessionName, int maxAttempts = 12)
    {
        var sts = ctx.Sts;
        Credentials? creds = null;
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                creds = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (creds is null)
        {
            Ensure(lastExc is not null, "AssumeRole exhausted its retries with no captured exception");
            throw lastExc;
        }

        var credKwargs = creds!;
        var probe = ctx.StsClient(credentials: credKwargs);
        AmazonServiceException? probeExc = null;

        foreach (var _ in Enumerable.Range(0, maxAttempts))
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                probeExc = null;
                break;
            }
            catch (AmazonServiceException exc)
            {
                probeExc = exc;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        if (probeExc is not null)
        {
            throw probeExc;
        }

        return ctx.S3Client(credentials: credKwargs);
    }

    /// <summary>
    /// A freshly attached inline policy can lag AssumeRole's own propagation; retry an unexpected
    /// AccessDenied on the call the check expects to SUCCEED, never on one it expects to fail.
    /// </summary>
    private static async Task<ListObjectsV2Response> AccessDeniedRetry(Func<Task<ListObjectsV2Response>> fn, int attempts = 10, double delayS = 3.0)
    {
        AmazonServiceException? lastExc = null;

        foreach (var _ in Enumerable.Range(0, attempts))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                lastExc = exc;

                if (exc.ErrorCode == "AccessDenied")
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(delayS));
                    continue;
                }

                throw;
            }
        }

        throw lastExc!;
    }

    /// <summary>
    /// Call fn(); return the ClientError's (Code, Message). An unexpected SUCCESS raises, so a target that
    /// accepts a call real AWS refuses cannot read as a code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
