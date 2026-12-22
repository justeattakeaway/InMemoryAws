using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>Operations for the features this cloud doesn't model (data protection policies).</summary>
internal sealed partial class InternalSnsClient
{
    public GetDataProtectionPolicyResponse GetDataProtectionPolicy(GetDataProtectionPolicyRequest request)
        => throw new NotSupportedException("GetDataProtectionPolicy is not supported.");

    public PutDataProtectionPolicyResponse PutDataProtectionPolicy(PutDataProtectionPolicyRequest request)
        => throw new NotSupportedException("PutDataProtectionPolicy is not supported.");
}
