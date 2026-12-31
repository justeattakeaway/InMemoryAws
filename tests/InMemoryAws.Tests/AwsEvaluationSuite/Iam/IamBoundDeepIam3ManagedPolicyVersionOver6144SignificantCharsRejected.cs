// Translated from behavioral/iam/check_iam_bound_deep_iam_3_managed_policy_version_over_6144_significant_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-managed-policy-version-over-6144-significant-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3ManagedPolicyVersionOver6144SignificantCharsRejected
{
    // IAM quotas reference: "Managed policy size: 6,144 characters" -- NOT adjustable, so a fixed
    // API constant rather than an account quota. IAM does not count whitespace toward it.
    private const int ManagedPolicySize = 6144;

    /// <summary>
    /// CreatePolicyVersion's 6,144-char limit excludes whitespace: 6,140 and 6,144 significant chars plus
    /// ~4 KB whitespace are accepted intact; 6,145 gets LimitExceeded, adds no version, and its
    /// SetAsDefault=True leaves the default version unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-managed-policy-version-over-6144-significant-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-psv-");
        var path = $"/{baseValue}/";
        JsonNode? small = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::sim2real-size-pad/v1",
            }),
        };
        var pol = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = baseValue, Path = path, PolicyDocument = Dumps(small) })).Policy;
        var arn = pol.Arn;
        ctx.OnCleanup(() => DeletePolicyFully(iam, arn));

        // ---- positive controls: 6,140 and exactly 6,144 significant chars, both raw-oversize ----
        var accepted = new Dictionary<string, JsonNode?>();

        foreach (var (n, makeDefault) in new[] { (6140, true), (ManagedPolicySize, false) })
        {
            var doc = PolicyOfLength(n);
            var text = WithWhitespace(doc);
            Ensure(
                SignificantLength(text) == n && text.Length > ManagedPolicySize + 4000,
                $"construction: {Py.Repr(SignificantLength(text))} significant / {Py.Repr(text.Length)} raw");
            var ver = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
            {
                PolicyArn = arn,
                PolicyDocument = text,
                SetAsDefault = makeDefault,
            })).PolicyVersion;
            accepted[ver.VersionId] = doc?.DeepClone();
            var got = AsDoc(
                Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = ver.VersionId })).PolicyVersion.Document)?.DeepClone());
            Ensure(Py.Equal(got, doc), $"version {Py.Repr(ver.VersionId)} ({n} significant chars) did not read back intact");
        }

        Ensure(
            (accepted.Keys.Order(StringComparer.Ordinal).ToList()).SequenceEqual(["v2", "v3"]),
            $"accepted versions were {Py.Repr(accepted.Keys.Order(StringComparer.Ordinal).ToList())}, expected v2 and v3");

        // ---- negative: 6,145 significant chars is REJECTED with LimitExceeded ----
        var overText = WithWhitespace(PolicyOfLength(ManagedPolicySize + 1));
        Ensure(SignificantLength(overText) == ManagedPolicySize + 1, "construction: over document size");
        var (code, message) = await Rejection(
            () => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = overText, SetAsDefault = true }),
            "CreatePolicyVersion(6145 significant chars)");
        Ensure(code == "LimitExceeded", $"CreatePolicyVersion over the managed size limit returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = "Cannot exceed quota for PolicySize: 6144";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");

        // ---- effect absent: no version added, default pointer not moved by the rejected call ----
        var versions = new List<PolicyVersion>();
        await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses)
        {
            foreach (var v in (page.Versions ?? []))
            {
                versions.Add(v);
            }
        }

        List<string> ids = (versions.Select(v => v.VersionId)).Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["v1", "v2", "v3"]), $"versions after the rejected call: {Py.Repr(ids)}");
        var defaults = versions.Where(v => v.IsDefaultVersion == true).Select(v => v.VersionId).ToList();
        Ensure(defaults.SequenceEqual(["v2"]), $"default version after the rejected SetAsDefault call: {Py.Repr(defaults)}");
        var meta = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Ensure(meta.DefaultVersionId == "v2", $"GetPolicy DefaultVersionId={Py.Repr(meta.DefaultVersionId)}");
        var defaultDoc = AsDoc(
            Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v2" })).PolicyVersion.Document)?.DeepClone());
        Ensure(Py.Equal(defaultDoc, accepted["v2"]), "default version content changed after the rejected call");
    }

    private static JsonNode? AsDoc(JsonNode? value)
    {
        if (value is JsonObject)
        {
            return value;
        }

        return JsonNode.Parse(Uri.UnescapeDataString(value!.GetValue<string>()));
    }

    /// <summary>
    /// ClientError (code, message) of fn(); on success, hand the result to on_accept and raise.
    /// </summary>
    private static async Task<(string, string)> Rejection<T>(Func<Task<T>> fn, string what, Action<T>? onAccept = null)
    {
        T resp = default!;
        try
        {
            resp = await fn();
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, e.Message);
        }

        if (onAccept is not null)
        {
            onAccept(resp);
        }

        throw Fail($"{what} was expected to be rejected but SUCCEEDED");
    }

    /// <summary>
    /// Delete every non-default version, then the policy; indifferent to prior cleanup state.
    /// </summary>
    private static async Task DeletePolicyFully(AmazonIdentityManagementServiceClient iam, string arn)
    {
        List<PolicyVersion> versions = default!;
        try
        {
            var versions2 = new List<PolicyVersion>();
            await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses)
            {
                foreach (var v in (page.Versions ?? []))
                {
                    versions2.Add(v);
                }
            }

            versions = versions2;
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "NoSuchEntity")
            {
                return;
            }

            throw;
        }

        foreach (var v in versions)
        {
            if (v.IsDefaultVersion != true)
            {
                await Ignore(
                    () => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = v.VersionId }),
                    "NoSuchEntity");
            }
        }

        await Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity");
    }
}
