export interface VersionInfo {
  version: string;
  commit: string;
  /** Build time (UTC, ISO 8601); empty for local builds. */
  builtAt: string;
  changes: { version: string; date: string; text: string }[];
}
