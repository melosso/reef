const responses = new Map<string, unknown>();

export const peek = <T>(url: string): T | undefined => responses.get(url) as T | undefined;

export const keep = (url: string, value: unknown): void => void responses.set(url, value);

export const forget = (): void => responses.clear();
