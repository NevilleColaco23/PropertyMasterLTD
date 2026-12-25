export interface AuthenticationSuccessData {
    accessToken: string;
    tokenType: string;
    expiresIn: number;
    username: string;
    email: string;
    isExternalLogin: string;
    externalAuthenticationProvider: string;
  }

/** The answer to a correct password when the user has two-step login on: nobody is signed in yet. */
export interface TwoFactorRequired {
  twoFactorRequired: true;
  /** Goes back to the API with the code, within five minutes. Kept in memory only. */
  ticket: string;
}

export type LoginAnswer = AuthenticationSuccessData | TwoFactorRequired;

export const needsCode = (answer: LoginAnswer | null): answer is TwoFactorRequired =>
  !!answer && (answer as TwoFactorRequired).twoFactorRequired === true;
