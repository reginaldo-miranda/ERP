namespace ERP.Application.Common.Interfaces;

/// <summary>
/// Serviço para consulta de dados cadastrais de empresa por CNPJ.
/// </summary>
public interface ICnpjService
{
    Task<CnpjConsultaDto?> ConsultarCnpjAsync(string cnpj, CancellationToken cancellationToken = default);
}

public class CnpjConsultaDto
{
    public string Cnpj { get; set; } = string.Empty;
    public string RazaoSocial { get; set; } = string.Empty;
    public string? NomeFantasia { get; set; }
    public string? InscricaoEstadual { get; set; }
    public string? Email { get; set; }
    public string? Telefone { get; set; }
    public string? Cep { get; set; }
    public string? Logradouro { get; set; }
    public string? Numero { get; set; }
    public string? Complemento { get; set; }
    public string? Bairro { get; set; }
    public string? Cidade { get; set; }
    public string? Uf { get; set; }
}
