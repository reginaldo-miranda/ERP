using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCamposEcommerceProduto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE "TerminaisPdv" ADD COLUMN IF NOT EXISTS "SerieNFCe" integer NULL;
                ALTER TABLE "RegimesTributarios" ADD COLUMN IF NOT EXISTS "AutoContingency" boolean NOT NULL DEFAULT false;
                ALTER TABLE "RegimesTributarios" ADD COLUMN IF NOT EXISTS "PastaArquivamentoXml" text NULL;
                ALTER TABLE "RegimesTributarios" ADD COLUMN IF NOT EXISTS "ReformaAtiva" boolean NOT NULL DEFAULT false;
                DROP INDEX IF EXISTS "IX_NotasFiscais_EmpresaId_ChaveAcesso";
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_NotasFiscais_EmpresaId_ChaveAcesso"
                    ON "NotasFiscais" ("EmpresaId", "ChaveAcesso")
                    WHERE "ChaveAcesso" IS NOT NULL AND "ChaveAcesso" <> '';
                """);

            migrationBuilder.AddColumn<int>(
                name: "AlturaCm",
                table: "Produtos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ComprimentoCm",
                table: "Produtos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LarguraCm",
                table: "Produtos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Marca",
                table: "Produtos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PesoGramas",
                table: "Produtos",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotasFiscais_EmpresaId_ChaveAcesso",
                table: "NotasFiscais");

            migrationBuilder.DropColumn(
                name: "SerieNFCe",
                table: "TerminaisPdv");

            migrationBuilder.DropColumn(
                name: "AutoContingency",
                table: "RegimesTributarios");

            migrationBuilder.DropColumn(
                name: "PastaArquivamentoXml",
                table: "RegimesTributarios");

            migrationBuilder.DropColumn(
                name: "ReformaAtiva",
                table: "RegimesTributarios");

            migrationBuilder.DropColumn(
                name: "AlturaCm",
                table: "Produtos");

            migrationBuilder.DropColumn(
                name: "ComprimentoCm",
                table: "Produtos");

            migrationBuilder.DropColumn(
                name: "LarguraCm",
                table: "Produtos");

            migrationBuilder.DropColumn(
                name: "Marca",
                table: "Produtos");

            migrationBuilder.DropColumn(
                name: "PesoGramas",
                table: "Produtos");

            migrationBuilder.CreateIndex(
                name: "IX_NotasFiscais_EmpresaId_ChaveAcesso",
                table: "NotasFiscais",
                columns: new[] { "EmpresaId", "ChaveAcesso" },
                unique: true);
        }
    }
}
