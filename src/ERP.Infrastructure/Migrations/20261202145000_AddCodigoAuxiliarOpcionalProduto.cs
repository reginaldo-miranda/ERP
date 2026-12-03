using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCodigoAuxiliarOpcionalProduto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Produtos_Codigo_EmpresaId",
                table: "Produtos");

            migrationBuilder.AlterColumn<string>(
                name: "Codigo",
                table: "Produtos",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.CreateIndex(
                name: "IX_Produtos_Codigo_EmpresaId",
                table: "Produtos",
                columns: new[] { "Codigo", "EmpresaId" },
                unique: true,
                filter: "\"Codigo\" IS NOT NULL AND \"Codigo\" <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Produtos_Codigo_EmpresaId",
                table: "Produtos");

            migrationBuilder.Sql("UPDATE \"Produtos\" SET \"Codigo\" = CAST(\"Id\" AS varchar(50)) WHERE \"Codigo\" IS NULL OR \"Codigo\" = '';");

            migrationBuilder.AlterColumn<string>(
                name: "Codigo",
                table: "Produtos",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Produtos_Codigo_EmpresaId",
                table: "Produtos",
                columns: new[] { "Codigo", "EmpresaId" },
                unique: true);
        }
    }
}
