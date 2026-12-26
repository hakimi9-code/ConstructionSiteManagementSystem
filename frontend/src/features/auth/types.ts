export type RegisterRequest = {
  email: string;
  confirmEmail: string;
  displayName: string;
  password: string;
};

export type LoginRequest = {
  email: string;
  password: string;
};

export type ConfirmEmailRequest = {
  userId: string;
  token: string;
};

export type ConfirmEmailResponse = { message: string };

export type CurrentUser = {
  id: string;
  email: string;
  displayName: string;
  emailConfirmed: boolean;
};

export type RegisterResponse = { message: string };
