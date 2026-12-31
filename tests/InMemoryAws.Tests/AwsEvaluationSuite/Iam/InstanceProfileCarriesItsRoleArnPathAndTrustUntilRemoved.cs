// Translated from behavioral/iam/check_instance_profile_carries_its_role_arn_path_and_trust_until_removed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-carries-its-role-arn-path-and-trust-until-removed</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileCarriesItsRoleArnPathAndTrustUntilRemoved
{
    private const string Check = "instance-profile-carries-its-role-arn-path-and-trust-until-removed";

    // : IAM is eventually consistent: each read after a write converges within this bound and returns
    // : as soon as the expected value or refusal holds.
    private const int ConvergeS = 40;

    private static readonly JsonNode? Ec2Trust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    /// <summary>
    /// An EC2 service role wired through an instance profile: the profile reports its own ARN and path and
    /// embeds the role's ARN, path and trust document; a second role is refused (one role per profile);
    /// removing the role empties both directions, and the deleted profile is gone.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-carries-its-role-arn-path-and-trust-until-removed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var partition = await Partition(ctx);
        var rolePath = $"/ec2/{FidelityContext.UniqueName("rp-")}/";
        var roleName = FidelityContext.UniqueName("sim2real-behav-ec2-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(Ec2Trust),
            Path = rolePath,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }), "NoSuchEntity"));
        var otherRole = FidelityContext.UniqueName("sim2real-behav-ec2-role2-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = otherRole,
            AssumeRolePolicyDocument = Dumps(Ec2Trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = otherRole }), "NoSuchEntity"));
        var roleArn = $"arn:{partition}:iam::{ctx.Account}:role{rolePath}{roleName}";

        var profilePath = $"/profiles/{FidelityContext.UniqueName("ip-")}/";
        var profile = FidelityContext.UniqueName("sim2real-behav-profile-");
        var created = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Path = profilePath,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).InstanceProfile;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }),
            "NoSuchEntity"));
        var profileArn = $"arn:{partition}:iam::{ctx.Account}:instance-profile{profilePath}{profile}";
        Ensure(created.Arn == profileArn, $"CreateInstanceProfile Arn {Py.Repr(created.Arn)} != {Py.Repr(profileArn)}");
        Ensure(created.Path == profilePath, $"CreateInstanceProfile Path {Py.Repr(created.Path)} != {Py.Repr(profilePath)}");
        Ensure(Py.Equal((created.Roles ?? []), Array.Empty<object>()), $"a new instance profile lists roles {Py.Repr((created.Roles ?? []))}");

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = roleName });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
            {
                InstanceProfileName = profile,
                RoleName = roleName,
            }),
            "NoSuchEntity"));
        var roles = await Converge(
            async () => ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []),
            rs => rs.Count == 1);
        Ensure(
            (roles.Select(r => (r.RoleName, r.Arn, r.Path)).ToList()).SequenceEqual([(roleName, roleArn, rolePath)]),
            $"GetInstanceProfile Roles {Py.Repr(roles.Select(r => (r.RoleName, r.Arn, r.Path)).ToList())}, expected exactly the one role with its ARN and path");
        var trust = PolicyDoc(roles[0].AssumeRolePolicyDocument);
        Ensure(Py.Equal(trust, Collapse(Ec2Trust)), $"the embedded role's trust document {Py.Repr(trust)} != the document sent");
        var forRole = await Converge(() => ProfilesFor(iam, roleName), got => got.SequenceEqual([(profile, profileArn)]));
        Ensure(
            forRole.SequenceEqual([(profile, profileArn)]),
            $"ListInstanceProfilesForRole {Py.Repr(forRole)}, expected exactly {Py.Repr(new List<(string, string)> { (profile, profileArn) })}");

        // One role per instance profile is a fixed limit: a second role is refused and not added.
        var got = Refusal(
            await Error(() => iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest
            {
                InstanceProfileName = profile,
                RoleName = otherRole,
            })),
            409);
        var limit = ("LimitExceeded", "Cannot exceed quota for InstanceSessionsPerInstanceProfile: 1");
        Ensure(got == limit, $"AddRoleToInstanceProfile with a second role: expected {Py.Repr(limit)}, got {Py.Repr(got)}");
        var names = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(names.SequenceEqual([roleName]), $"after the refused add the profile lists {Py.Repr(names)}, expected only the first role");
        Ensure((await ProfilesFor(iam, otherRole)).Count == 0, "the refused role reports an instance profile");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = roleName });
        roles = await Converge(
            async () => ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []),
            rs => Py.Equal(rs, Array.Empty<object>()));
        Ensure(Py.Equal(roles, Array.Empty<object>()), $"after RemoveRoleFromInstanceProfile the profile lists {roles.Count} role(s)");
        forRole = await Converge(() => ProfilesFor(iam, roleName), got => got.Count == 0);
        Ensure(forRole.Count == 0, $"after removal ListInstanceProfilesForRole {Py.Repr(forRole)}, expected none");

        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile });
        var gone = ("NoSuchEntity", $"Instance Profile {profile} cannot be found.");
        got = Refusal(await EventualError(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })), 404);
        Ensure(got == gone, $"GetInstanceProfile on the deleted profile: expected {Py.Repr(gone)}, got {Py.Repr(got)}");
        got = Refusal(
            await EventualError(() => iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest
            {
                InstanceProfileName = profile,
                RoleName = roleName,
            })),
            404);
        Ensure(got == gone, $"AddRoleToInstanceProfile on the deleted profile: expected {Py.Repr(gone)}, got {Py.Repr(got)}");
        // The role outlives its profile.
        Ensure((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.Arn == roleArn, "the role did not survive its profile");
    }

    private static async Task<List<(string, string)>> ProfilesFor(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        var found = new List<(string, string)>();
        await foreach (var page in iam.Paginators.ListInstanceProfilesForRole(new ListInstanceProfilesForRoleRequest { RoleName = roleName }).Responses)
        {
            foreach (var p in (page.InstanceProfiles ?? []))
            {
                found.Add((p.InstanceProfileName, p.Arn));
            }
        }

        return found.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal).ToList();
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
    /// The error response of fn(); a call that succeeds raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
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

        throw Fail($"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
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
