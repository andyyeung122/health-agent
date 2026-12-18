import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { VerifyCodeForm } from "./VerifyCodeForm";

afterEach(cleanup);

describe("VerifyCodeForm", () => {
  it("renders a labelled code field and a trust checkbox that starts ticked", () => {
    render(<VerifyCodeForm action={async () => ({})} />);

    expect(screen.getByLabelText("Sign-in code").getAttribute("autocomplete")).toBe("one-time-code");
    expect((screen.getByLabelText("Trust this device for 30 days") as HTMLInputElement).checked).toBe(true);
  });

  it("shows the server's error as an alert", async () => {
    render(<VerifyCodeForm action={async () => ({ error: "That code is incorrect or has expired." })} />);
    fireEvent.change(screen.getByLabelText("Sign-in code"), { target: { value: "WRONGCDE" } });

    fireEvent.click(screen.getByRole("button", { name: "Verify" }));

    expect((await screen.findByRole("alert")).textContent).toBe("That code is incorrect or has expired.");
  });

  it("sends intent=resend from the resend button, which skips the required-code check", async () => {
    const action = vi.fn(async () => ({ message: "We sent you a new code." }));
    render(<VerifyCodeForm action={action} />);
    // Browsers honour formnovalidate; jsdom doesn't, so fill the field and check the attribute instead.
    expect(screen.getByRole("button", { name: "Send a new code" }).hasAttribute("formnovalidate")).toBe(true);
    fireEvent.change(screen.getByLabelText("Sign-in code"), { target: { value: "ignored" } });

    fireEvent.click(screen.getByRole("button", { name: "Send a new code" }));

    expect((await screen.findByRole("status")).textContent).toBe("We sent you a new code.");
    expect((action.mock.calls[0] as unknown[])[1]).toBeInstanceOf(FormData);
    expect(((action.mock.calls[0] as unknown[])[1] as FormData).get("intent")).toBe("resend");
  });
});
