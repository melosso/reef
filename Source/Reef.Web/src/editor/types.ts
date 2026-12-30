export interface FieldOption {
  disabledReason?: string;
  recordApi?: boolean;
  forModels?: boolean;
  value: string | number | boolean;
  label: string;
}

export interface CatalogField {
  key: string;
  label: string;
  kind: 'text' | 'password' | 'textarea' | 'code' | 'number' | 'bool' | 'select' | 'list' | 'json' | 'table';
  tooltip?: string;
  placeholder?: string;
  required?: boolean;
  hidden?: boolean;
  advanced?: boolean;
  runSetting?: boolean;
  format?: string;
  options?: FieldOption[];
  optionsSource?: string;
  showWhen?: { key: string; values?: string[] | null };
  pair?: { columnKey: string; modeKey?: string | null } | null;
  default?: unknown;
  columns?: CatalogField[];
}

export type Options = Record<string, FieldOption[]>;

export type Config = Record<string, unknown>;
