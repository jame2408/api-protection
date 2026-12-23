using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApiKeyManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRequestSignatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RequiresSignature",
                table: "ScopeRegistry",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "KeyPrefix",
                table: "ApiKeys",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "KeyHash",
                table: "ApiKeys",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AddColumn<string>(
                name: "CredentialType",
                table: "ApiKeys",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Bearer");

            migrationBuilder.AddColumn<byte[]>(
                name: "PublicKeySpki",
                table: "ApiKeys",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublicKeyThumbprint",
                table: "ApiKeys",
                type: "character varying(43)",
                maxLength: 43,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SignatureNonces",
                columns: table => new
                {
                    KeyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Nonce = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SignatureNonces", x => new { x.KeyId, x.Nonce });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_PublicKeyThumbprint",
                table: "ApiKeys",
                column: "PublicKeyThumbprint",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApiKeys_Credential",
                table: "ApiKeys",
                sql: "(\"CredentialType\" = 'Bearer' AND \"KeyHash\" IS NOT NULL AND \"KeyPrefix\" IS NOT NULL\n    AND \"PublicKeySpki\" IS NULL AND \"PublicKeyThumbprint\" IS NULL)\nOR (\"CredentialType\" = 'Signature' AND \"KeyHash\" IS NULL AND \"KeyPrefix\" IS NULL AND \"KeyLastFour\" IS NULL\n    AND \"PublicKeySpki\" IS NOT NULL AND \"PublicKeyThumbprint\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_SignatureNonces_ExpiresAt",
                table: "SignatureNonces",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SignatureNonces");

            migrationBuilder.DropIndex(
                name: "IX_ApiKeys_PublicKeyThumbprint",
                table: "ApiKeys");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ApiKeys_Credential",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "RequiresSignature",
                table: "ScopeRegistry");

            migrationBuilder.DropColumn(
                name: "CredentialType",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "PublicKeySpki",
                table: "ApiKeys");

            migrationBuilder.DropColumn(
                name: "PublicKeyThumbprint",
                table: "ApiKeys");

            migrationBuilder.AlterColumn<string>(
                name: "KeyPrefix",
                table: "ApiKeys",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "KeyHash",
                table: "ApiKeys",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);
        }
    }
}
