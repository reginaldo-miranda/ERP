using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExpedicaoMarketplaceELocalizacaoProduto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LocalizacaoEstoque",
                table: "Produtos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DanfeImpressaEm",
                table: "PedidosMarketplaceImportados",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DespachadoEm",
                table: "PedidosMarketplaceImportados",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PickingImpressoEm",
                table: "PedidosMarketplaceImportados",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatusExpedicao",
                table: "PedidosMarketplaceImportados",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_PedidosMarketplaceImportados_EmpresaId_StatusExpedicao",
                table: "PedidosMarketplaceImportados",
                columns: new[] { "EmpresaId", "StatusExpedicao" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PedidosMarketplaceImportados_EmpresaId_StatusExpedicao",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "LocalizacaoEstoque",
                table: "Produtos");

            migrationBuilder.DropColumn(
                name: "DanfeImpressaEm",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "DespachadoEm",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "PickingImpressoEm",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "StatusExpedicao",
                table: "PedidosMarketplaceImportados");
        }
    }
}
