using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnaliseDocumentos.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OcrLayout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OcrLayoutJson",
                schema: "app",
                table: "DocumentPages",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OcrLayoutJson",
                schema: "app",
                table: "DocumentPages");
        }
    }
}
