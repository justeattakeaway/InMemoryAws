// Translated from behavioral/iam/check_list_policy_versions_entries_agree_with_get_policy_version_as_default_moves.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-policy-versions-entries-agree-with-get-policy-version-as-default-moves</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPolicyVersionsEntriesAgreeWithGetPolicyVersionAsDefaultMoves
{
    private const string Check = "list-policy-versions-entries-agree-with-get-policy-version-as-default-moves";

    private static readonly JsonNode? Docs = new JsonObject
    {
        ["v1"] = Doc("sqs:ListQueues"),
        ["v2"] = Doc("sns:ListTopics"),
        ["v3"] = Doc("logs:DescribeLogGroups"),
    };

    /// <summary>
    /// Each ListPolicyVersions entry matches GetPolicyVersion on VersionId, IsDefaultVersion and CreateDate
    /// as the default moves, and deleting v2 leaves v1 and v3 with unchanged identifiers. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/access_policies_managed-versioning.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-policy-versions-entries-agree-with-get-policy-version-as-default-moves")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-pv-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(Docs!["v1"]),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(RemovePolicy(iam, arn));

        var second = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Dumps(Docs!["v2"]),
            SetAsDefault = false,
        })).PolicyVersion;
        var third = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Dumps(Docs!["v3"]),
            SetAsDefault = true,
        })).PolicyVersion;
        Ensure(
            (second.VersionId, third.VersionId) == ("v2", "v3"),
            $"new versions were numbered {Py.Repr(second.VersionId)} and {Py.Repr(third.VersionId)}");

        var listed = await Settle(iam, arn, new HashSet<string> { "v1", "v2", "v3" }, "v3");
        await Agree(iam, arn, listed, "default v3");

        await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = arn, VersionId = "v1" });
        listed = await Settle(iam, arn, new HashSet<string> { "v1", "v2", "v3" }, "v1");
        await Agree(iam, arn, listed, "default moved back to v1");
        var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Ensure(policy.DefaultVersionId == "v1", $"GetPolicy DefaultVersionId {Py.Repr(policy.DefaultVersionId)}, expected 'v1'");

        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = "v2" });
        listed = await Settle(iam, arn, new HashSet<string> { "v1", "v3" }, "v1");
        await Agree(iam, arn, listed, "after deleting v2");

        (string, string) got = default!;
        GetPolicyVersionResponse answer = default!;
        var succeeded1 = false;
        try
        {
            answer = await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v2" });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            got = (exc.ErrorCode, exc.Message);
        }

        if (succeeded1)
        {
            throw Fail($"GetPolicyVersion of the deleted v2 succeeded: {Py.Repr(answer)}");
        }

        var want = ("NoSuchEntity", $"Policy {arn} version v2 does not exist or is not attachable.");
        Ensure(got == want, $"GetPolicyVersion of the deleted v2 answered {Py.Repr(got)}, expected {Py.Repr(want)}");
    }

    private static JsonNode? Doc(string action)
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Sid"] = "Only", ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = "*" }),
        };
    }

    /// <summary>
    /// Delete every non-default version of `arn`, then the policy; a policy already gone is fine.
    /// </summary>
    private static Func<Task> RemovePolicy(AmazonIdentityManagementServiceClient iam, string arn)
    {
        async Task Undo()
        {
            try
            {
                await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses)
                {
                    foreach (var v in (page.Versions ?? []))
                    {
                        if (v.IsDefaultVersion != true)
                        {
                            await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = v.VersionId });
                        }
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

        return Undo;
    }

    /// <summary>
    /// ListPolicyVersions for `arn` across all pages, keyed by VersionId.
    /// </summary>
    private static async Task<Dictionary<string, PolicyVersion>> Versions(AmazonIdentityManagementServiceClient iam, string arn)
    {
        var outValue = new Dictionary<string, PolicyVersion>();

        await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses)
        {
            foreach (var v in (page.Versions ?? []))
            {
                outValue[v.VersionId] = v;
            }
        }

        return outValue;
    }

    /// <summary>
    /// Poll the listing until it holds exactly `ids` with `default` as the one default.
    /// </summary>
    private static async Task<Dictionary<string, PolicyVersion>> Settle(AmazonIdentityManagementServiceClient iam, string arn, HashSet<string> ids, string defaultValue, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var listed = await Versions(iam, arn);
            var defaults = listed.Where(x => x.Value.IsDefaultVersion == true).Select(x => x.Key).ToHashSet();

            if (listed.Keys.ToHashSet().SetEquals(ids) && defaults.SetEquals([defaultValue]))
            {
                return listed;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail(
                    $"after {budgetS}s ListPolicyVersions shows {Py.Repr(listed)} with default {Py.Repr(defaults.Order(StringComparer.Ordinal).ToList())}; expected {Py.Repr(ids.Order(StringComparer.Ordinal).ToList())} with default {Py.Repr(defaultValue)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static async Task Agree(AmazonIdentityManagementServiceClient iam, string arn, Dictionary<string, PolicyVersion> listed, string stage)
    {
        foreach (var (vid, entry) in (listed.Select(x => (x.Key, x.Value))))
        {
            var got = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = vid })).PolicyVersion;

            foreach (var field in new[] { "VersionId", "IsDefaultVersion", "CreateDate" })
            {
                Ensure(
                    Py.Equal(Member(entry, field), Member(got, field)),
                    $"{stage}, {vid} {field}: ListPolicyVersions has {Py.Repr(Member(entry, field))}, GetPolicyVersion has {Py.Repr(Member(got, field))}");
            }

            Ensure(
                Py.Equal(Document(got.Document), Docs![vid]),
                $"{stage}, GetPolicyVersion {vid} Document {Py.Repr(Document(got.Document))}, expected {Py.Repr(Docs![vid])}");
            Ensure(
                entry.Document is null,
                $"{stage}, ListPolicyVersions {vid} carried a Document {Py.Repr(entry.Document)}; the listing returns no policy text");
        }
    }
}
