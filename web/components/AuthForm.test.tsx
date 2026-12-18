import { afterEach, describe, expect, it } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { AuthForm } from "./AuthForm";

afterEach(cleanup);

const failingAction = async () => ({ error: "Email or password is incorrect." });

describe.each(["sign-in", "sign-up"] as const)("AuthForm (%s)", (mode) => {
  it("renders labelled email and password fields", () => {
    render(<AuthForm mode={mode} action={failingAction} />);

    expect(screen.getByLabelText("Email").getAttribute("type")).toBe("email");
    expect(screen.getByLabelText("Password").getAttribute("type")).toBe("password");
  });

  it("shows the server's error as an alert", async () => {
    render(<AuthForm mode={mode} action={failingAction} />);
    fireEvent.change(screen.getByLabelText("Email"), { target: { value: "a@example.com" } });
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "correct horse battery" } });

    fireEvent.click(screen.getByRole("button"));

    expect((await screen.findByRole("alert")).textContent).toBe("Email or password is incorrect.");
  });
});

it("asks for 12 characters only when creating an account", () => {
  render(<AuthForm mode="sign-up" action={failingAction} />);
  expect(screen.getByLabelText("Password").getAttribute("minlength")).toBe("12");
  cleanup();

  render(<AuthForm mode="sign-in" action={failingAction} />);
  expect(screen.getByLabelText("Password").getAttribute("minlength")).toBeNull();
});
