import { ApiError, type FieldError } from './api';

export function fieldErrors() {
  let errors = $state<FieldError[]>([]);
  return {
    read(error: unknown) {
      errors = error instanceof ApiError ? error.errors : [];
    },
    clear() {
      errors = [];
    },
    invalid: (field: string) => (errors.some((e) => e.field === field) ? ('true' as const) : undefined),
  };
}
