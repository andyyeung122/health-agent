import { describe, expect, it } from "vitest";
import { parseSetCookie } from "./setCookie";

describe("parseSetCookie", () => {
  it("keeps the BFF's session cookie name, value and attributes", () => {
    const cookie = parseSetCookie(
      "ha_session=CfDJ8Ab-c_d=; expires=Fri, 18 Dec 2026 23:00:00 GMT; path=/; samesite=lax; httponly",
    );

    expect(cookie).toEqual({
      name: "ha_session",
      value: "CfDJ8Ab-c_d=",
      options: {
        expires: new Date("2026-12-18T23:00:00Z"),
        path: "/",
        sameSite: "lax",
        httpOnly: true,
        secure: false,
      },
    });
  });

  it("reads a deletion (empty value, past expiry) and the Secure flag", () => {
    const cookie = parseSetCookie("ha_session=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; secure; samesite=lax; httponly");

    expect(cookie.value).toBe("");
    expect(cookie.options.expires?.getTime()).toBe(0);
    expect(cookie.options.secure).toBe(true);
  });
});
