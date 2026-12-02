using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CloudShell.Persistence.Migrations.CloudShell;

[DbContext(typeof(CloudShellDbContext))]
[Migration("20261202130000_AddResourceTags")]
public sealed partial class AddResourceTags : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "TagsJson", table: "ResourceRegistrations", nullable: true);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "TagsJson", table: "ResourceRegistrations");
}
