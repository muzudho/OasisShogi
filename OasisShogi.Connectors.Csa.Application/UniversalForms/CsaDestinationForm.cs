namespace OasisShogi.Connectors.Csa.Application.UniversalForms;
public static class CsaDestinationForm
{
    public static global::GameOasis.Shared.UniversalForms.FormDefinition Definition { get; } = global::GameOasis.Shared.UniversalForms.FormResources.Load(typeof(CsaDestinationForm).Assembly, "csa-destination.json");
}
