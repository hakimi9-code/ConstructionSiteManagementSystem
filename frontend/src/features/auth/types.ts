export type CurrentUser = {
  id: string;
  email: string;
  displayName: string;
  emailConfirmed: boolean;
};

export type RegisterResponse = { message: string };
