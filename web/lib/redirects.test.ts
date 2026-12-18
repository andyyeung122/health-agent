import { describe, expect, it } from "vitest";
import { redirectFor } from "./redirects";

describe("redirectFor", () => {
  it.each([
    ["/", false, { to: "/sign-in" }],
    ["/", true, null],
    ["/about", false, null],
    ["/about", true, null],
    ["/sign-in", false, null],
    ["/sign-in", true, { to: "/" }],
    ["/sign-up", false, null],
    ["/sign-up", true, { to: "/" }],
    ["/sign-in/verify", false, null],
    ["/session-expired", true, { to: "/sign-in", clearSession: true }],
    ["/session-expired", false, { to: "/sign-in", clearSession: true }],
  ])("%s with session=%s → %j", (path, hasSession, expected) => {
    expect(redirectFor(path, hasSession)).toEqual(expected);
  });
});
