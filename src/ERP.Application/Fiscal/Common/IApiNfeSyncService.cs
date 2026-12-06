namespace ERP.Application.Fiscal.Common;

/// <summary>
/// Sincroniza cadastro de empresa, configurações fiscais (CSC/ambiente/numeração)
/// e certificado digital A1 do ERP para o microsserviço externo api_nfe.
/// </summary>
public interface IApiNfeSyncService
{
    Task SincronizarEmpresaAsync(int empresaId, CancellationToken cancellationToken = default);

    Task SincronizarCertificadoAsync(
        int empresaId,
        byte[] pfxBytes,
        string nomeArquivo,
        string senha,
        CancellationToken cancellationToken = default);

    Task<bool> SincronizarCertificadoDoBancoAsync(
        int empresaId,
        CancellationToken cancellationToken = default);
}
