namespace ERP.Infrastructure.Services.Fiscal;

public class ApiNfeOptions
{
    public const string SectionName = "ApiNfe";

    public bool Enabled { get; set; } = false;
    public string BaseUrl { get; set; } = "http://localhost:3333";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 30;
}
