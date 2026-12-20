export interface MenuItem {
  label: string;
  keys?: string;
  disabled?: boolean;
  danger?: boolean;
  run: () => void;
}
