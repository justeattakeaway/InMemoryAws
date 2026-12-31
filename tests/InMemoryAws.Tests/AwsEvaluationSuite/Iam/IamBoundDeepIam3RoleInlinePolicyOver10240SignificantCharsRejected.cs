// Translated from behavioral/iam/check_iam_bound_deep_iam_3_role_inline_policy_over_10240_significant_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-role-inline-policy-over-10240-significant-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3RoleInlinePolicyOver10240SignificantCharsRejected
{
    // IAM quotas reference: "Role policy size: 10,240 characters" (aggregate of a role's inline
    // policies) -- NOT adjustable, so a fixed API constant. IAM does not count whitespace toward it.
    private const int RolePolicySize = 10240;
    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// PutRolePolicy's 10,240-char limit excludes whitespace: 10,241 significant chars gets LimitExceeded
    /// and stores nothing, 10,240 plus ~4 KB whitespace is accepted and read back intact, and replacing it
    /// with 10,241 gets LimitExceeded leaving the stored policy unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-role-inline-policy-over-10240-significant-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-psr-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Trust,
            Description = "sim2real policy-size check",
        });
        ctx.OnCleanup(() => DeleteRoleFully(iam, role));

        var overText = WithWhitespace(PolicyOfLength(RolePolicySize + 1));
        Ensure(SignificantLength(overText) == RolePolicySize + 1, "construction: over document size");

        // ---- negative on an empty role: 10,241 significant chars is REJECTED ----
        var (code, message) = await Rejection(
            () => iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "over", PolicyDocument = overText }),
            "PutRolePolicy(10241 significant chars, empty role)");
        Ensure(code == "LimitExceeded", $"PutRolePolicy over the role limit returned {Py.Repr(code)}, expected 'LimitExceeded'");
        var expected = $"Maximum policy size of 10240 bytes exceeded for role {role}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        var names = await RolePolicyNames(iam, role);
        Ensure(names.Count == 0, $"rejected inline policy left state behind: ListRolePolicies={Py.Repr(names)}");

        // ---- positive control: exactly 10,240 significant chars + ~4 KB whitespace is ACCEPTED ----
        var atDoc = PolicyOfLength(RolePolicySize);
        var atText = WithWhitespace(atDoc);
        Ensure(
            SignificantLength(atText) == RolePolicySize && atText.Length > RolePolicySize + 4000,
            $"construction: {Py.Repr(SignificantLength(atText))} significant / {Py.Repr(atText.Length)} raw");
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "at-limit", PolicyDocument = atText });
        var got = AsDoc(
            Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(got, atDoc), "GetRolePolicy did not read back the 10,240-character policy intact");

        // ---- negative on replace: the same name with 10,241 significant chars is REJECTED ----
        (code, message) = await Rejection(
            () => iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = "at-limit", PolicyDocument = overText }),
            "PutRolePolicy(replace with 10241 significant chars)");
        Ensure(code == "LimitExceeded", $"replacing with an oversize document returned {Py.Repr(code)}, expected 'LimitExceeded'");
        expected = $"Maximum policy size of 10240 bytes exceeded for role {role}";
        Ensure(message == expected, $"message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
        names = await RolePolicyNames(iam, role);
        Ensure(names.SequenceEqual(["at-limit"]), $"ListRolePolicies after the rejected replace: {Py.Repr(names)}");
        var still = AsDoc(
            Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = "at-limit" })).PolicyDocument)?.DeepClone());
        Ensure(Py.Equal(still, atDoc), "the rejected replace modified the stored 10,240-character policy");
    }

    private static async Task<List<string>> RolePolicyNames(AmazonIdentityManagementServiceClient iam, string role)
    {
        var found = new List<string>();
        await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = role }).Responses)
        {
            foreach (var n in (page.PolicyNames ?? []))
            {
                found.Add(n);
            }
        }

        return found.Order(StringComparer.Ordinal).ToList();
    }

    private static async Task DeleteRoleFully(AmazonIdentityManagementServiceClient iam, string role)
    {
        List<string> names = default!;
        try
        {
            names = await RolePolicyNames(iam, role);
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
            await Ignore(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = n }), "NoSuchEntity");
        }

        await Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity");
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
}
