export interface LogEntry {
  line: number;
  timestamp: string | null;
  level: string | null;
  severity: string | null;
  message: string;
  details: string | null;
}
