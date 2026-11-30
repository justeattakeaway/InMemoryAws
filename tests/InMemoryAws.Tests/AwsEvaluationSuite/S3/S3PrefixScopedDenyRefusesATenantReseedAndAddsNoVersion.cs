// Translated from behavioral/s3/check_s3_prefix_scoped_deny_refuses_a_tenant_reseed_and_adds_no_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-prefix-scoped-deny-refuses-a-tenant-reseed-and-adds-no-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PrefixScopedDenyRefusesATenantReseedAndAddsNoVersion
{
    /// <summary>
    /// A bucket-policy Deny on PutObject scoped to one tenant prefix refuses the owner's re-seed there
    /// with an explicit-deny AccessDenied and adds no version, while the other tenant's re-seed
    /// succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-prefix-scoped-deny-refuses-a-tenant-reseed-and-adds-no-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-tenant-", "s3-prefix-scoped-deny-refuses-a-tenant-reseed-and-adds-no-version", tagKey: "sim2real-check");
        await S3Fidelity.EnableVersioning(s3, bucket);
        var keys = Tenants.ToDictionary(t => t, t => $"{t}/index.html", StringComparer.Ordinal);
        foreach (var key in keys.Values)
        {
            await s3.PutObjectAsync(Seed(bucket, key));
        }

        var deniedPrefix = Tenants[1];
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "FreezeTenant",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = "*" },
                ["Action"] = "s3:PutObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{deniedPrefix}/*",
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        var probe = $"{deniedPrefix}/probe.txt";
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = probe, ContentBody = "p" })),
            o => o == "AccessDenied",
            "the prefix-scoped deny takes effect",
            intervalSeconds: 2.0);

        var denied = keys[deniedPrefix];
        var got = await S3Fidelity.ErrorPair(() => s3.PutObjectAsync(Seed(bucket, denied)), "the call succeeded where real AWS rejects it");
        Ensure(
            got == ("AccessDenied", S3Fidelity.ExplicitDenyRefusal(ctx, "PutObject", $"arn:aws:s3:::{bucket}/{denied}")),
            $"the re-seed under the denied prefix must be an explicit-deny AccessDenied; got {S3Fidelity.Repr(got)}");
        await s3.PutObjectAsync(Seed(bucket, keys[Tenants[0]]));
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var key in keys.Values)
        {
            counts[key] = (await S3Fidelity.Versions(s3, bucket, key)).Count;
        }

        Ensure(
            counts.Count == 2 && counts[keys[Tenants[0]]] == 2 && counts[denied] == 1,
            $"only the allowed tenant may gain a version; versions per key are {Py.Repr(counts)}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutObjectAsync(Seed(bucket, denied))),
            o => o == S3Fidelity.Ok,
            "the re-seed succeeds once the deny is removed",
            intervalSeconds: 2.0);
        var restored = (await S3Fidelity.Versions(s3, bucket, denied)).Count;
        Ensure(restored == 2, $"the one accepted re-seed after the deny is lifted must add exactly one version; got {restored}");
    }

    private static readonly string[] Tenants = ["onyx-test", "demo-tenant"];

    private static readonly byte[] Index = "<!DOCTYPE html><html><body><h1>Welcome</h1></body></html>"u8.ToArray();

    /// <summary><c>s3.put_object(Bucket=bucket, Key=key, Body=_INDEX, ContentType="text/html")</c>.</summary>
    private static PutObjectRequest Seed(string bucket, string key) =>
        new() { BucketName = bucket, Key = key, InputStream = new MemoryStream(Index), ContentType = "text/html" };
}
