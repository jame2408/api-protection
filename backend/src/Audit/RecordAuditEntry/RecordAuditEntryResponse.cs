namespace ApiKeyManagement.Audit.RecordAuditEntry;

/// <param name="Recorded">False when the event was acknowledged without adding an entry.</param>
public record RecordAuditEntryResponse(bool Recorded);
