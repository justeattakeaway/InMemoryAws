// Translated from behavioral/iam/check_policy_version_ids_are_not_reused_after_deletes_at_the_version_limit.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-version-ids-are-not-reused-after-deletes-at-the-version-limit</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVersionIdsAreNotReusedAfterDeletesAtTheVersionLimit
{
    private const string Check = "policy-version-ids-are-not-reused-after-deletes-at-the-version-limit";

    /// <summary>
    /// At the five-version limit DeletePolicyVersion succeeds and frees one slot, and a new version takes
    /// the next number rather than a freed one, so deleting v2 and v4 leaves v1, v3, v5, v6, v7. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies_managed-versioning.html
    /// </summary>
    [Test]
    [DisplayName("iam.policy-version-ids-are-not-reused-after-deletes-at-the-version-limit")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-pvid-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Doc("first"),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(Purge(iam, arn));

        foreach (var n in Enumerable.Range(2, 4))
        {
            var made = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = Doc($"n{n}") })).PolicyVersion;
            Ensure(made.VersionId == $"v{n}", $"version {n} was numbered {Py.Repr(made.VersionId)}");
        }

        Ensure(
            (await VersionIds(iam, arn)).SetEquals(["v1", "v2", "v3", "v4", "v5"]),
            $"the full policy lists {Py.Repr((await VersionIds(iam, arn)).Order(StringComparer.Ordinal).ToList())}");

        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = "v2" });
        var sixth = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = Doc("n6") })).PolicyVersion;
        Ensure(sixth.VersionId == "v6", $"the version after deleting v2 was {Py.Repr(sixth.VersionId)}");

        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = "v4" });
        var seventh = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Doc("n7"),
            SetAsDefault = true,
        })).PolicyVersion;
        Ensure((seventh.VersionId, seventh.IsDefaultVersion!.Value) == ("v7", true), $"the version after deleting v4 was {Py.Repr(seventh)}");

        var listed = await VersionIds(iam, arn);
        Ensure(listed.SetEquals(["v1", "v3", "v5", "v6", "v7"]), $"the policy now lists {Py.Repr(listed)}");
        var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Ensure(policy.DefaultVersionId == "v7", $"GetPolicy default is {Py.Repr(policy.DefaultVersionId)}");

        JsonNode? body = Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v6" })).PolicyVersion.Document);
        JsonNode? sid = (Py.IsString(body) ? JsonNode.Parse(body!.GetValue<string>()) : body)!["Statement"]![0]!["Sid"];
        Ensure(Py.Equal(sid, "n6"), $"v6 holds the document marked {Py.Repr(sid)}, expected the sixth write");

        (string, string) got = default!;
        foreach (var gone in new[] { "v2", "v4" })
        {
            got = await RefusedWith(() => iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = gone }));
            Ensure(
                got == ("NoSuchEntity", $"Policy {arn} version {gone} does not exist or is not attachable."),
                $"GetPolicyVersion on deleted {gone} gave {Py.Repr(got)}");
        }

        got = await RefusedWith(() => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = Doc("n8") }));
        Ensure(
            got == ("LimitExceeded", "A managed policy can have up to 5 versions. Before you create a new version, you must delete an existing version."),
            $"a sixth concurrent version gave {Py.Repr(got)}");
        Ensure((await VersionIds(iam, arn)).SetEquals(listed), "the refused create changed the version list");
    }

    /// <summary>
    /// A document told apart from its siblings by its Sid; the policy is attached to nothing.
    /// </summary>
    private static string Doc(string marker)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = marker,
                ["Effect"] = "Allow",
                ["Action"] = "iam:ListUserTags",
                ["Resource"] = "*",
            }),
        });
    }

    /// <summary>
    /// (code, message) of the refusal `fn` meets; an accepted call raises.
    /// </summary>
    private static Task<(string Code, string Message)> RefusedWith<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, returned => $"the call should have been refused; it returned {Py.Repr(returned)}");

    private static async Task<HashSet<string>> VersionIds(AmazonIdentityManagementServiceClient iam, string arn)
    {
        var pages = iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses;

        var found = new HashSet<string>();
        await foreach (var page in pages)
        {
            foreach (var v in (page.Versions ?? []))
            {
                found.Add(v.VersionId);
            }
        }

        return found;
    }

    /// <summary>
    /// Cleanup: delete every non-default version, then the policy; only NoSuchEntity means gone.
    /// </summary>
    private static Func<Task> Purge(AmazonIdentityManagementServiceClient iam, string arn)
    {
        async Task Go()
        {
            try
            {
                var pages = iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses;

                var found = new List<PolicyVersion>();
                await foreach (var page in pages)
                {
                    foreach (var v in (page.Versions ?? []))
                    {
                        found.Add(v);
                    }
                }

                foreach (var v in found)
                {
                    if (v.IsDefaultVersion != true)
                    {
                        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = v.VersionId });
                    }
                }

                await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        return Go;
    }
}
