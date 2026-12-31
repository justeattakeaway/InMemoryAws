// Translated from behavioral/iam/check_e2e_service_role_setup.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.e2e-service-role-setup</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eServiceRoleSetup
{
    private const string Check = "e2e-service-role-setup";

    // : IAM is eventually consistent: each read after a write converges within this bound and returns
    // : as soon as the expected value or refusal holds.
    private const int ConvergeS = 60;

    /// <summary>
    /// Service role setup as IaC does it: the role reports its ARN, path and trust document, the policy
    /// attaches and detaches, and both resources are gone after delete.
    /// </summary>
    [Test]
    [DisplayName("iam.e2e-service-role-setup")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = await Partition(ctx);
        // Create a role with Lambda trust policy
        var lambdaTrust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var path = $"/sim2real/{FidelityContext.UniqueName("p-")}/";
        var createdRole = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = lambdaTrust,
            Path = path,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var expectedRoleArn = $"arn:{partition}:iam::{ctx.Account}:role{path}{roleName}";
        Ensure(createdRole.Arn == expectedRoleArn, $"CreateRole Arn {Py.Repr(createdRole.Arn)} != {Py.Repr(expectedRoleArn)}");
        Ensure(createdRole.Path == path, $"CreateRole Path {Py.Repr(createdRole.Path)} != {Py.Repr(path)}");

        // Create a minimal policy allowing s3:GetObject on sim2real-behav-* resources
        var s3PolicyDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:{partition}:s3:::sim2real-behav-*/*",
            }),
        });
        var policyName = FidelityContext.UniqueName("sim2real-behav-pol-");
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = s3PolicyDoc,
            Path = path,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));
        var expectedArn = $"arn:{partition}:iam::{ctx.Account}:policy{path}{policyName}";
        Ensure(policyArn == expectedArn, $"expected policy Arn {Py.Repr(expectedArn)}, got {Py.Repr(policyArn)}");

        // Attach the policy to the role
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn }),
            "NoSuchEntity"));
        var count = await Converge(
            async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.AttachmentCount!.Value,
            c => c == 1);
        Ensure(count == 1, $"expected GetPolicy AttachmentCount 1 after attach, got {Py.Repr(count)}");

        // GetRole reports the role's ARN, path and the trust document that was sent.
        var roleData = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(roleData.Arn == expectedRoleArn, $"GetRole Arn {Py.Repr(roleData.Arn)} != {Py.Repr(expectedRoleArn)}");
        Ensure(roleData.Path == path, $"GetRole Path {Py.Repr(roleData.Path)} != {Py.Repr(path)}");
        var trust = PolicyDoc(roleData.AssumeRolePolicyDocument);
        var sent = PolicyDoc(lambdaTrust);
        Ensure(Py.Equal(trust, sent), $"GetRole trust document {Py.Repr(trust)} != the document sent {Py.Repr(sent)}");

        // List attached policies, verify the policy is there
        var resp = await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName });
        var attachedArns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attachedArns.Contains(policyArn), $"Policy {policyArn} not found in attached policies: {Py.Repr(attachedArns)}");

        // Detach the policy and verify it's gone
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        var attachedArns2 = await Converge(
            async () => ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList(),
            arns => !arns.Contains(policyArn));
        Ensure(!attachedArns2.Contains(policyArn), $"Policy {policyArn} still attached after detach");
        count = await Converge(
            async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.AttachmentCount!.Value,
            c => c == 0);
        Ensure(count == 0, $"expected GetPolicy AttachmentCount 0 after detach, got {Py.Repr(count)}");

        // Delete the policy, then prove it gone: by-ARN read, path listing, mutation on the dead ARN.
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
        var policyGone = ("NoSuchEntity", $"Policy {policyArn} was not found.");
        var got = Refusal(await EventualError(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })), 404);
        Ensure(got == policyGone, $"GetPolicy on the deleted policy: expected {Py.Repr(policyGone)}, got {Py.Repr(got)}");

        var listed = await Converge(
            async () =>
            {
                var found = new List<string>();
                await foreach (var page in iam.Paginators.ListPolicies(new ListPoliciesRequest { Scope = "Local", PathPrefix = path }).Responses)
                {
                    foreach (var p in (page.Policies ?? []))
                    {
                        found.Add(p.Arn);
                    }
                }

                return found;
            },
            arns => !arns.Contains(policyArn));
        Ensure(!listed.Contains(policyArn), $"deleted policy still listed under its path: {Py.Repr(listed)}");
        var policyUnattachable = ("NoSuchEntity", $"Policy {policyArn} does not exist or is not attachable.");
        got = Refusal(
            await EventualError(() => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
            {
                PolicyArn = policyArn,
                PolicyDocument = s3PolicyDoc,
            })),
            404);
        Ensure(got == policyUnattachable, $"CreatePolicyVersion on the deleted policy: expected {Py.Repr(policyUnattachable)}, got {Py.Repr(got)}");

        // Delete the role, then prove it gone the same way.
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var roleGone = ("NoSuchEntity", $"The role with name {roleName} cannot be found.");
        got = Refusal(await EventualError(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })), 404);
        Ensure(got == roleGone, $"GetRole on the deleted role: expected {Py.Repr(roleGone)}, got {Py.Repr(got)}");

        var roles = await Converge(
            async () =>
            {
                var found2 = new List<string>();
                await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses)
                {
                    foreach (var r in (page.Roles ?? []))
                    {
                        found2.Add(r.RoleName);
                    }
                }

                return found2;
            },
            names => names.Count == 0);
        Ensure(roles.Count == 0, $"deleted role still listed under its path: {Py.Repr(roles)}");
        got = Refusal(await EventualError(() => iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = roleName, Description = "x" })), 404);
        Ensure(got == roleGone, $"UpdateRole on the deleted role: expected {Py.Repr(roleGone)}, got {Py.Repr(got)}");
    }

    /// <summary>
    /// The caller's partition, taken from its own ARN — never a literal 'aws'.
    /// </summary>
    private static async Task<string> Partition(FidelityContext ctx)
    {
        var arn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var parts = arn.Split(":").ToList();
        Ensure(
            parts.Count > 2 && parts[0] == "arn" && !string.IsNullOrEmpty(parts[1]),
            $"GetCallerIdentity returned Arn {Py.Repr(arn)}, from which no partition can be read");
        return parts[1];
    }

    /// <summary>
    /// Re-read until ok(value) holds or the bound passes; return the last value read.
    /// </summary>
    private static async Task<T> Converge<T>(Func<Task<T>> probe, Func<T, bool> ok, int timeoutS = ConvergeS, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            var value = await probe();

            if (ok(value) || FidelityTime.Monotonic() >= deadline)
            {
                return value;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// Like _error, but a call that still succeeds is retried until the bound passes (IAM's deletes
    /// propagate eventually); a success at the deadline raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> EventualError<T>(Func<Task<T>> fn, int timeoutS = ConvergeS, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            T result = default!;
            try
            {
                result = await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"expected the call to be rejected within {timeoutS}s, but it still succeeds: {Py.Repr(result)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// (code, message) of a refusal, after grading its HTTP status class (AWS answers `status`).
    /// </summary>
    private static (string, string) Refusal(AmazonServiceException resp, int status)
    {
        var err = resp;
        var gotStatus = (int)resp.StatusCode;
        Ensure(gotStatus / 100 == status / 100, $"expected HTTP {status / 100}xx for {Py.Repr(err.ErrorCode)}, got {Py.Repr(gotStatus)}");
        return (err.ErrorCode, err.Message);
    }

    /// <summary>
    /// A policy document as a comparable value: parsed from JSON (URL-decoded when IAM returns it encoded),
    /// with each single-element list read as its one element, as IAM treats them alike.
    /// </summary>
    private static JsonNode? PolicyDoc(string? doc)
    {
        return doc is null ? null : Collapse(JsonNode.Parse(doc.TrimStart().StartsWith('%') ? Uri.UnescapeDataString(doc) : doc));
    }

    private static JsonNode? Collapse(JsonNode? value)
    {
        if (value is JsonArray list)
        {
            var items = list.Select(Collapse).ToList();
            return items.Count == 1 ? items[0] : JsonList(items);
        }

        if (value is JsonObject map)
        {
            return new JsonObject(map.Select(x => KeyValuePair.Create(x.Key, Collapse(x.Value)?.DeepClone())));
        }

        return value;
    }
}
