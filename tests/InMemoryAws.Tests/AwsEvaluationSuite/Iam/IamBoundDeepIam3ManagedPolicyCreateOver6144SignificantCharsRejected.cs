// Translated from behavioral/iam/check_iam_bound_deep_iam_3_managed_policy_create_over_6144_significant_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-managed-policy-create-over-6144-significant-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3ManagedPolicyCreateOver6144SignificantCharsRejected
{
    // IAM quotas reference: "Managed policy size: 6,144 characters" -- NOT adjustable, so a fixed
    // API constant rather than an account quota. IAM does not count whitespace toward it.
    private const int ManagedPolicySize = 6144;

    /// <summary>
    /// CreatePolicy's 6,144-char limit excludes whitespace: 6,140 significant chars plus ~4 KB whitespace
    /// is accepted and reads back intact, while 6,145 with the same padding gets LimitExceeded and leaves
    /// no policy in ListPolicies.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-managed-policy-create-over-6144-significant-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-psz-");
        var path = $"/{baseValue}/";
        var underName = $"{baseValue}-under";
        var overName = $"{baseValue}-over";

        // ---- positive control: 6,140 significant chars + ~4 KB whitespace is ACCEPTED ----
        var underDoc = PolicyOfLength(6140);
        var underText = WithWhitespace(underDoc);
        Ensure(SignificantLength(underText) == 6140, $"construction: {Py.Repr(SignificantLength(underText))} significant chars");
        Ensure(
            underText.Length > ManagedPolicySize + 4000,
            $"construction: raw length {Py.Repr(underText.Length)} must exceed the limit by the whitespace pad");
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = underName, Path = path, PolicyDocument = underText })).Policy;
        var underArn = created.Arn;
        ctx.OnCleanup(() => DeletePolicyFully(iam, underArn));
        Ensure(created.DefaultVersionId == "v1", $"new policy default version {Py.Repr(created.DefaultVersionId)}");

        var back = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = underArn, VersionId = "v1" })).PolicyVersion;
        Ensure(back.IsDefaultVersion!.Value == true, $"v1 IsDefaultVersion={Py.Repr(back.IsDefaultVersion)}");
        var got = AsDoc(Document(back.Document)?.DeepClone());
        Ensure(
            Py.Equal(got, underDoc),
            $"GetPolicyVersion did not read back the accepted document intact: {Py.Repr(SignificantLength(DumpsCompact(got)))} significant chars vs 6140");

        // ---- negative: 6,145 significant chars, same padding, is REJECTED with LimitExceeded ----
        var overDoc = PolicyOfLength(6145);
        var overText = WithWhitespace(overDoc);
        Ensure(SignificantLength(overText) == 6145, $"construction: {Py.Repr(SignificantLength(overText))} significant chars");

        void Leaked(CreatePolicyResponse resp)
        {
            var leakedArn = resp.Policy.Arn;
            ctx.OnCleanup(() => DeletePolicyFully(iam, leakedArn));
        }

        var (code, message) = await Rejection(
            () => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = overName, Path = path, PolicyDocument = overText }),
            "CreatePolicy(6145 significant chars)",
            Leaked);
        Ensure(code == "LimitExceeded", $"CreatePolicy over the managed size limit returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = "Cannot exceed quota for PolicySize: 6144";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");

        // ---- effect absent: the path-scoped listing shows the control and NOT the rejected name ----
        List<string> names = [];

        foreach (var _ in Enumerable.Range(0, 30))
        {
            names = await ListLocalPolicyNames(iam, path);

            if (names.Contains(underName))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(names.Contains(underName), $"accepted policy {Py.Repr(underName)} never appeared under {Py.Repr(path)}: {Py.Repr(names)}");
        Ensure(!names.Contains(overName), $"rejected policy {Py.Repr(overName)} is present in ListPolicies: {Py.Repr(names)}");
        Ensure(names.SequenceEqual([underName]), $"ListPolicies under the run-unique path returned {Py.Repr(names)}");

        var overArn = underArn[..^underName.Length] + overName;
        (code, message) = await Rejection(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = overArn }), "GetPolicy(rejected name)");
        Ensure(code == "NoSuchEntity", $"GetPolicy on the rejected policy returned {Py.Repr(code)}, expected 'NoSuchEntity'");
        expected = $"Policy {overArn} was not found.";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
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

    private static async Task<List<string>> ListLocalPolicyNames(AmazonIdentityManagementServiceClient iam, string path)
    {
        List<string> names = [];

        await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local", PathPrefix = path }).Responses)
        {
            names.AddRange((page.Policies ?? []).Select(p => p.PolicyName));
        }

        return names.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Delete every non-default version, then the policy; indifferent to prior cleanup state.
    /// </summary>
    private static async Task DeletePolicyFully(AmazonIdentityManagementServiceClient iam, string arn)
    {
        List<PolicyVersion> versions = default!;
        try
        {
            var versions1 = new List<PolicyVersion>();
            await foreach (var page in iam.Paginators.ListPolicyVersions(new ListPolicyVersionsRequest { PolicyArn = arn }).Responses)
            {
                foreach (var v in (page.Versions ?? []))
                {
                    versions1.Add(v);
                }
            }

            versions = versions1;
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
