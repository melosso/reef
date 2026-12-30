// Replaces the example password, or inserts the reference at the cursor
export function insertSecret(text: string, reference: string, cursor = text.length) {
  return text.includes('***') ? text.replace('***', () => reference) : text.slice(0, cursor) + reference + text.slice(cursor);
}
