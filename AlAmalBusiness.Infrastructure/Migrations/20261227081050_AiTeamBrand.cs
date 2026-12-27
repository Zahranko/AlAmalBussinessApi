using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AlAmalBusiness.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiTeamBrand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrandAccent",
                table: "AiTeamSettings",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#F6EFE8");

            migrationBuilder.AddColumn<string>(
                name: "BrandGuide",
                table: "AiTeamSettings",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "الشعار: الأم والطفل بالأزرق الداكن والأزرق السماوي، يبقى في الزاوية السفلية اليسرى على خلفية بيضاء. الألوان: الأزرق الداكن للعناوين والأشكال الأساسية، الأزرق السماوي للمسات والتفاصيل، الكريمي الدافئ للخلفيات. الخط: Tajawal (عريض للعناوين). الصور: حقيقية ودافئة وفيها حنان وطمأنينة، إضاءة طبيعية ناعمة، مساحات هادئة، بدون زحمة عناصر. الإحساس: مستشفى نساء موثوق منذ عقود، راقٍ وبسيط، غير تجاري وغير صاخب.");

            migrationBuilder.AddColumn<string>(
                name: "BrandPrimary",
                table: "AiTeamSettings",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#00557A");

            migrationBuilder.AddColumn<string>(
                name: "BrandSecondary",
                table: "AiTeamSettings",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#1B9BD7");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BrandAccent",
                table: "AiTeamSettings");

            migrationBuilder.DropColumn(
                name: "BrandGuide",
                table: "AiTeamSettings");

            migrationBuilder.DropColumn(
                name: "BrandPrimary",
                table: "AiTeamSettings");

            migrationBuilder.DropColumn(
                name: "BrandSecondary",
                table: "AiTeamSettings");
        }
    }
}
