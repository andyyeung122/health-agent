export type Redirect = { to: string; clearSession?: boolean } | null;

// Optimistic check on cookie presence only; getCurrentUser() asks the BFF whether it's really valid.
export function redirectFor(pathname: string, hasSession: boolean): Redirect {
  // Reached when the BFF rejected the cookie: drop it here, or "/" and "/sign-in" would bounce forever.
  if (pathname === "/session-expired") return { to: "/sign-in", clearSession: true };
  const signedInOnly = pathname === "/" || pathname === "/medicines" || pathname.startsWith("/bills/");
  if (signedInOnly && !hasSession) return { to: "/sign-in" };
  if ((pathname === "/sign-in" || pathname === "/sign-up") && hasSession) return { to: "/" };
  return null;
}
