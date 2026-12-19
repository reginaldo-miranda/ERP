using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMarketplaceFase3PedidosNfe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ValorFrete",
                table: "PedidosVenda",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "AlertaCancelamentoPendente",
                table: "PedidosMarketplaceImportados",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CodigoRastreio",
                table: "PedidosMarketplaceImportados",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DataEnvioRastreio",
                table: "PedidosMarketplaceImportados",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ErroEnvioNotaFiscal",
                table: "PedidosMarketplaceImportados",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalInvoiceId",
                table: "PedidosMarketplaceImportados",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoAlerta",
                table: "PedidosMarketplaceImportados",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NotaFiscalEnviadaEm",
                table: "PedidosMarketplaceImportados",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NotaFiscalId",
                table: "PedidosMarketplaceImportados",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PossuiItensSemVinculo",
                table: "PedidosMarketplaceImportados",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "StatusCanal",
                table: "PedidosMarketplaceImportados",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Transportadora",
                table: "PedidosMarketplaceImportados",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UrlRastreio",
                table: "PedidosMarketplaceImportados",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PedidosMarketplaceImportados_EmpresaId_PedidoVendaId",
                table: "PedidosMarketplaceImportados",
                columns: new[] { "EmpresaId", "PedidoVendaId" });

            migrationBuilder.CreateIndex(
                name: "IX_PedidosMarketplaceImportados_NotaFiscalId",
                table: "PedidosMarketplaceImportados",
                column: "NotaFiscalId");

            migrationBuilder.AddForeignKey(
                name: "FK_PedidosMarketplaceImportados_NotasFiscais_NotaFiscalId",
                table: "PedidosMarketplaceImportados",
                column: "NotaFiscalId",
                principalTable: "NotasFiscais",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PedidosMarketplaceImportados_NotasFiscais_NotaFiscalId",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropIndex(
                name: "IX_PedidosMarketplaceImportados_EmpresaId_PedidoVendaId",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropIndex(
                name: "IX_PedidosMarketplaceImportados_NotaFiscalId",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "ValorFrete",
                table: "PedidosVenda");

            migrationBuilder.DropColumn(
                name: "AlertaCancelamentoPendente",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "CodigoRastreio",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "DataEnvioRastreio",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "ErroEnvioNotaFiscal",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "ExternalInvoiceId",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "MotivoAlerta",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "NotaFiscalEnviadaEm",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "NotaFiscalId",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "PossuiItensSemVinculo",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "StatusCanal",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "Transportadora",
                table: "PedidosMarketplaceImportados");

            migrationBuilder.DropColumn(
                name: "UrlRastreio",
                table: "PedidosMarketplaceImportados");
        }
    }
}
