import { afterEach, expect, it } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import { AccountMenu } from "./AccountMenu";

afterEach(cleanup);

it("links to medicines, shows the email and posts the session's CSRF token with sign-out", () => {
  const { container } = render(<AccountMenu email="a@example.com" csrfToken="csrf-value" signOut={async () => {}} />);

  expect(screen.getByRole("link", { name: "Medicines" }).getAttribute("href")).toBe("/medicines");
  expect(screen.getByText("a@example.com")).toBeTruthy();
  expect(screen.getByRole("button", { name: "Sign out" })).toBeTruthy();
  const hidden = container.querySelector<HTMLInputElement>('input[type="hidden"][name="csrfToken"]');
  expect(hidden?.value).toBe("csrf-value");
});
