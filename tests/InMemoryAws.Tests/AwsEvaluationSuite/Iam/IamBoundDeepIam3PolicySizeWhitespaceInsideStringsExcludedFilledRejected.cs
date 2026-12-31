// Translated from behavioral/iam/check_iam_bound_deep_iam_3_policy_size_whitespace_inside_strings_excluded_filled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-policy-size-whitespace-inside-strings-excluded-filled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3PolicySizeWhitespaceInsideStringsExcludedFilledRejected
{
    private const string Check = "iam-bound-deep-iam-3-policy-size-whitespace-inside-strings-excluded-filled-rejected";

    // IAM quotas reference -- both NOT adjustable, so fixed API constants.
    private const int ManagedPolicySize = 6144;
    private const int UserPolicySize = 2048;

    /// <summary>
    /// IAM's size count excludes whitespace inside JSON strings: a 6,144-char managed policy with 40
    /// in-string spaces and a 2,048-char user inline policy with 20 are accepted with spaces preserved;
    /// filling those spaces with non-whitespace gets LimitExceeded.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-policy-size-whitespace-inside-strings-excluded-filled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-psw-");
        var path = $"/{baseValue}/";

        // ---- managed: 6,144 significant + 40 in-string spaces is ACCEPTED, read back intact ----
        var mOk = WithInnerSpaces(PolicyOfLength(ManagedPolicySize), 40, " ");
        var mOkText = DumpsCompact(mOk);
        Ensure(
            SignificantLength(mOkText) == ManagedPolicySize && mOkText.Length == ManagedPolicySize + 40,
            $"construction: {Py.Repr(SignificantLength(mOkText))} significant / {Py.Repr(mOkText.Length)} raw");
        var pol = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = $"{baseValue}-ok", Path = path, PolicyDocument = mOkText })).Policy;
        var okArn = pol.Arn;
        ctx.OnCleanup(() => DeletePolicyFully(iam, okArn));
        var got = AsDoc(
            Document((await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = okArn, VersionId = "v1" })).PolicyVersion.Document)?.DeepClone());
        Ensure(Py.Equal(got, mOk), "managed policy with in-string spaces did not read back intact (spaces lost or altered)");

        // ---- managed: the same 40 positions filled with 'k' (6,184 significant) is REJECTED ----
        var mBadText = DumpsCompact(WithInnerSpaces(PolicyOfLength(ManagedPolicySize), 40, "k"));
        Ensure(mBadText.Length == mOkText.Length, "construction: filled document must have the same raw length");

        void Leaked(CreatePolicyResponse resp)
        {
            var leakedArn = resp.Policy.Arn;
            ctx.OnCleanup(() => DeletePolicyFully(iam, leakedArn));
        }

        var (code, message) = await Rejection(
            () => iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = $"{baseValue}-filled", Path = path, PolicyDocument = mBadText }),
            "CreatePolicy(in-string spaces filled, 6184 significant)",
            Leaked);
        Ensure(code == "LimitExceeded", $"filled managed document returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = "Cannot exceed quota for PolicySize: 6144";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        List<string> names = [];

        foreach (var _ in Enumerable.Range(0, 30))
        {
            names = await ListLocalPolicyNames(iam, path);

            if (names.Contains($"{baseValue}-ok"))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(names.SequenceEqual([$"{baseValue}-ok"]), $"ListPolicies under the run-unique path: {Py.Repr(names)}");

        // ---- user inline: 2,048 significant + 20 in-string spaces is ACCEPTED, read back intact ----
        var user = $"{baseValue}-u";
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => DeleteUserFully(iam, user));
        var uOk = WithInnerSpaces(PolicyOfLength(UserPolicySize), 20, " ");
        var uOkText = DumpsCompact(uOk);
        Ensure(SignificantLength(uOkText) == UserPolicySize, "construction: user control size");
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "p", PolicyDocument = uOkText });
        got = AsDoc(
            Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "p" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(got, uOk), "user inline policy with in-string spaces did not read back intact");

        // ---- user inline: replacing it with the filled (2,068 significant) document is REJECTED ----
        var uBadText = DumpsCompact(WithInnerSpaces(PolicyOfLength(UserPolicySize), 20, "k"));
        (code, message) = await Rejection(
            () => iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = "p", PolicyDocument = uBadText }),
            "PutUserPolicy(in-string spaces filled, 2068 significant)");
        Ensure(code == "LimitExceeded", $"filled user inline document returned {Py.Repr(code)}, expected 'LimitExceeded'");
        expected = $"Maximum policy size of 2048 bytes exceeded for user {user}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var still = AsDoc(
            Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = "p" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(still, uOk), "the rejected replace modified the stored user inline policy");
    }

    /// <summary>
    /// Insert `spaces` characters of `fill` inside the LAST resource string, before its final character
    /// (inside the S3 object key, so the ARN stays well-formed).
    /// </summary>
    private static JsonNode? WithInnerSpaces(JsonNode? doc, int spaces, string fill)
    {
        var outValue = JsonNode.Parse(Dumps(doc));
        var res = outValue!["Statement"]![0]!["Resource"]!.AsArray();
        var last = res[^1]!.GetValue<string>();
        res[^1] = last[..^1] + Repeat(fill, spaces) + last[^1..];
        return outValue;
    }

    private static async Task<List<string>> UserPolicyNames(AmazonIdentityManagementServiceClient iam, string user)
    {
        var found = new List<string>();
        await foreach (var page in iam.Paginators.ListUserPolicies(new ListUserPoliciesRequest { UserName = user }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                found.Add(n);
            }
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    private static async Task DeleteUserFully(AmazonIdentityManagementServiceClient iam, string user)
    {
        List<string> names = default!;
        try
        {
            names = await UserPolicyNames(iam, user);
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "NoSuchEntity")
            {
                return;
            }

            throw;
        }

        foreach (var n in names)
        {
            await Ignore(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = n }), "NoSuchEntity");
        }

        await Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity");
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
