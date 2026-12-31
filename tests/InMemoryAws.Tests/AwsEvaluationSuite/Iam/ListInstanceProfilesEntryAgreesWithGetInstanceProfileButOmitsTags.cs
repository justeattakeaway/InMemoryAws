// Translated from behavioral/iam/check_list_instance_profiles_entry_agrees_with_get_instance_profile_but_omits_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-instance-profiles-entry-agrees-with-get-instance-profile-but-omits-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListInstanceProfilesEntryAgreesWithGetInstanceProfileButOmitsTags
{
    private const string Check = "list-instance-profiles-entry-agrees-with-get-instance-profile-but-omits-tags";

    private static readonly (string, string, string, string, string) ProfileFields = ("Arn", "CreateDate", "InstanceProfileId", "InstanceProfileName", "Path");
    private static readonly (string, string, string, string, string, string) RoleFields = ("Arn", "CreateDate", "Path", "RoleId", "RoleName", "AssumeRolePolicyDocument");

    private static readonly string Ec2Trust = Dumps(new JsonObject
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
    /// A ListInstanceProfiles entry matches GetInstanceProfile on identity, path and its role, before and
    /// after the role is removed, while only GetInstanceProfile returns the profile's tags. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListInstanceProfiles.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-instance-profiles-entry-agrees-with-get-instance-profile-but-omits-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = "/" + FidelityContext.UniqueName("sim2real-ip-path-") + "/";
        var role = FidelityContext.UniqueName("sim2real-ip-role-");
        var profile = FidelityContext.UniqueName("sim2real-ip-");
        List<Tag> profileTags = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "tier", Value = "batch-workers" }];

        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            Path = path,
            AssumeRolePolicyDocument = Ec2Trust,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));

        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profile, Path = path, Tags = profileTags });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }),
            "NoSuchEntity"));

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        ctx.OnCleanup(Teardown(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role }),
            "NoSuchEntity"));

        var listed = await Poll(
            () => Entry(iam, path, profile),
            e => e is not null && (e!.Roles ?? []).Count == 1,
            "the profile to list with its role");
        var got = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile;
        Compare(listed, got, "with its role");
        Ensure(
            (got.Roles ?? [])[0].RoleName == role,
            $"the profile's role is {Py.Repr((got.Roles ?? [])[0].RoleName)}, expected the role added to it");
        var wantArn = $"arn:aws:iam::{ctx.Account}:instance-profile{path}{profile}";
        Ensure(got.Arn == wantArn, $"profile Arn {Py.Repr(got.Arn)}, expected {Py.Repr(wantArn)}");

        Dictionary<string, string> gotTags = (got.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        var wantTags = profileTags.ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(gotTags, wantTags), $"GetInstanceProfile Tags {Py.Repr(gotTags)}, expected {Py.Repr(wantTags)}");
        Ensure(listed!.Tags is null, $"ListInstanceProfiles returned Tags {Py.Repr((listed?.Tags ?? []))}; the listing omits tags");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        var emptied = await Poll(
            () => Entry(iam, path, profile),
            e => e is not null && Py.Equal((e!.Roles ?? []), Array.Empty<object>()),
            "the listed profile to drop its role");
        var gotEmpty = await Poll(
            async () => (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile,
            p => Py.Equal((p.Roles ?? []), Array.Empty<object>()),
            "GetInstanceProfile to drop the role");
        Compare(emptied, gotEmpty, "after the role was removed");
        Ensure(gotEmpty.InstanceProfileId == got.InstanceProfileId, "removing the role changed the profile's InstanceProfileId");
    }

    /// <summary>
    /// The ListInstanceProfiles entry for `name` under `prefix`, across every page, or None.
    /// </summary>
    private static async Task<InstanceProfile?> Entry(AmazonIdentityManagementServiceClient iam, string prefix, string name)
    {
        await foreach (var page in iam.Paginators.ListInstanceProfiles(new ListInstanceProfilesRequest { PathPrefix = prefix }).Responses)
        {
            foreach (var item in (page.InstanceProfiles ?? []))
            {
                if (item!.InstanceProfileName == name)
                {
                    return item;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Re-run `read` until `done(result)` holds; raise naming `what` when the budget runs out.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> read, Func<T, bool> done, string what, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            var result = await read();

            if (done(result))
            {
                return result;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"after {budgetS}s still waiting for {what}; last read {Py.Repr(result)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static void Compare(InstanceProfile? listed, InstanceProfile got, string stage)
    {
        foreach (var field in new[] { ProfileFields.Item1, ProfileFields.Item2, ProfileFields.Item3, ProfileFields.Item4, ProfileFields.Item5 })
        {
            Ensure(
                Py.Equal(Member(listed!, field), Member(got, field)),
                $"{stage}, {field}: ListInstanceProfiles has {Py.Repr(Member(listed!, field))}, GetInstanceProfile has {Py.Repr(Member(got, field))}");
        }

        Ensure(
            (listed!.Roles ?? []).Count == (got.Roles ?? []).Count,
            $"{stage}: ListInstanceProfiles carries {(listed!.Roles ?? []).Count} role(s), GetInstanceProfile {(got.Roles ?? []).Count}");

        foreach (var (mine, theirs) in (listed!.Roles ?? []).Zip((got.Roles ?? [])))
        {
            foreach (var field in new[]
            {
                RoleFields.Item1,
                RoleFields.Item2,
                RoleFields.Item3,
                RoleFields.Item4,
                RoleFields.Item5,
                RoleFields.Item6,
            })
            {
                Ensure(
                    Py.Equal(Member(mine, field), Member(theirs, field)),
                    $"{stage}, role {field}: listed {Py.Repr(Member(mine, field))}, got {Py.Repr(Member(theirs, field))}");
            }
        }
    }
}
