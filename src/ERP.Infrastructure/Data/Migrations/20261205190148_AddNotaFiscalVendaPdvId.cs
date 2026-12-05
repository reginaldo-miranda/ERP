using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNotaFiscalVendaPdvId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "VendaPdvId",
                table: "NotasFiscais",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotasFiscais_VendaPdvId",
                table: "NotasFiscais",
                column: "VendaPdvId");

            migrationBuilder.AddColumn<bool>(
                name: "AutoContingency",
                table: "RegimesTributarios",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ReformaAtiva",
                table: "RegimesTributarios",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PastaArquivamentoXml",
                table: "RegimesTributarios",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotasFiscais_VendaPdvId",
                table: "NotasFiscais");

            migrationBuilder.DropColumn(
                name: "VendaPdvId",
                table: "NotasFiscais");

            migrationBuilder.DropColumn(
                name: "AutoContingency",
                table: "RegimesTributarios");

            migrationBuilder.DropColumn(
                name: "ReformaAtiva",
                table: "RegimesTributarios");

            migrationBuilder.DropColumn(
                name: "PastaArquivamentoXml",
                table: "RegimesTributarios");
        }
    }
}
