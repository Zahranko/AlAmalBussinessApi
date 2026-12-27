using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiTeamImageStudio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PostId",
                table: "AiRuns",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SourceBytes",
                table: "AiPostImages",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiRuns_PostId",
                table: "AiRuns",
                column: "PostId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiRuns_PostId",
                table: "AiRuns");

            migrationBuilder.DropColumn(
                name: "PostId",
                table: "AiRuns");

            migrationBuilder.DropColumn(
                name: "SourceBytes",
                table: "AiPostImages");
        }
    }
}
