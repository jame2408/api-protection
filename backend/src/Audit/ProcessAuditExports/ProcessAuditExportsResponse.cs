namespace ApiKeyManagement.Audit.ProcessAuditExports;

public record ProcessAuditExportsResponse(int Completed, int Failed = 0);
