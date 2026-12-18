export type RelayedCookie = {
  name: string;
  value: string;
  options: {
    expires?: Date;
    maxAge?: number;
    path?: string;
    sameSite?: "lax" | "strict" | "none";
    httpOnly: boolean;
    secure: boolean;
  };
};

// Parses one Set-Cookie header from the BFF so Next.js can set the same cookie on the browser.
// Domain is dropped on purpose: the browser only ever talks to the Next.js host.
export function parseSetCookie(header: string): RelayedCookie {
  const [pair, ...attributes] = header.split(";").map((part) => part.trim());
  const eq = pair.indexOf("=");
  const cookie: RelayedCookie = {
    name: pair.slice(0, eq),
    value: pair.slice(eq + 1),
    options: { httpOnly: false, secure: false },
  };
  for (const attribute of attributes) {
    const i = attribute.indexOf("=");
    const key = (i < 0 ? attribute : attribute.slice(0, i)).toLowerCase();
    const value = i < 0 ? "" : attribute.slice(i + 1);
    if (key === "expires") cookie.options.expires = new Date(value);
    else if (key === "max-age") cookie.options.maxAge = Number(value);
    else if (key === "path") cookie.options.path = value;
    else if (key === "samesite") cookie.options.sameSite = value.toLowerCase() as "lax" | "strict" | "none";
    else if (key === "httponly") cookie.options.httpOnly = true;
    else if (key === "secure") cookie.options.secure = true;
  }
  return cookie;
}
