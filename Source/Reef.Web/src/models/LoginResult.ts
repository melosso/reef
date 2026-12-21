import type { SessionData } from './SessionData';

export interface LoginResult extends SessionData {
  mfaRequired?: boolean;
  mfaSessionId?: string;
  mfaMethod?: string;
}
