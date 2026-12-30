export interface McpSettings {
  revision: number;
  enabled: boolean;
  shareNewWorkflows: boolean;
  allowDrafts: boolean;
  allowScripts: boolean;
  workflows: Record<string, boolean>;
  sharePreferences: boolean;
  preferences: string[];
  skills: Record<string, string>;
}
