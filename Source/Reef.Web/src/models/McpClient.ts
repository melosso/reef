export interface McpClient {
  id: string;
  name: string;
  lastUsedAt?: string | null;
  canRun: boolean;
  canChange: boolean;
}
