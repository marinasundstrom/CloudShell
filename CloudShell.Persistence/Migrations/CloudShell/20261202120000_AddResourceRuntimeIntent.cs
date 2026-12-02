using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CloudShell.Persistence.Migrations.CloudShell;

[DbContext(typeof(CloudShellDbContext))]
[Migration("20261202120000_AddResourceRuntimeIntent")]
public sealed partial class AddResourceRuntimeIntent : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>(name: "DesiredRunning", table: "ResourceRegistrations", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "DesiredRunning", table: "ResourceRegistrations");
}
