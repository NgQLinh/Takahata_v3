const LOGGED_IN_USERNAME_KEY = "logged_in_username";

export const setLoggedInUsername = (username: string) => {
  localStorage.setItem(LOGGED_IN_USERNAME_KEY, username.trim());
};

export const getLoggedInUsername = () => {
  return localStorage.getItem(LOGGED_IN_USERNAME_KEY)?.trim() ?? "";
};

export const clearLoggedInUsername = () => {
  localStorage.removeItem(LOGGED_IN_USERNAME_KEY);
};
