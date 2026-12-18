namespace ERP.Infrastructure.Services.Marketplaces;

public class ApiIntegracoesOptions
{
    public const string SectionName = "ApiIntegracoes";

    public string BaseUrl { get; set; } = "http://localhost:3000";
    public string AdminApiKey { get; set; } = "dev-admin-key-change-me";
    public string? PublicBaseUrl { get; set; }
}
