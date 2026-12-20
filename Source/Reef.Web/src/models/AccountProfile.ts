export interface AccountProfile {
  username: string;
  displayName?: string | null;
  email?: string | null;
  role?: string;
  mfaEnabled?: boolean;
  mfaMethod?: string | null;
  emailMfaAvailable?: boolean;
}
