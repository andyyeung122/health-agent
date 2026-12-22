import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { StatusControls, type StatusState } from "./StatusControls";
import type { BillStatus } from "@/lib/types";

afterEach(cleanup);

const noop = vi.fn(async (): Promise<StatusState> => ({}));
const show = (status: BillStatus, action: (state: StatusState, form: FormData) => Promise<StatusState> = noop) =>
  render(<StatusControls billId={7} status={status} csrfToken="t" action={action} />);

describe("StatusControls", () => {
  it.each([
    ["uploaded", "Move to Reviewing", null],
    ["reviewing", "Move to Negotiating", false],
    ["negotiating", "Move to Resolved", true],
  ] as const)("%s → one button, %s; savings field required: %s", (status, button, savingsRequired) => {
    show(status);

    expect(screen.getAllByRole("button").map((b) => b.textContent)).toEqual([button]);
    const savings = screen.queryByLabelText("Savings found (USD)");
    if (savingsRequired === null) expect(savings).toBeNull();
    else expect(savings?.hasAttribute("required")).toBe(savingsRequired);
    expect(screen.getByRole("heading", { name: "Demo controls" })).toBeTruthy();
  });

  it("renders nothing for a resolved bill", () => {
    const { container } = show("resolved");
    expect(container.innerHTML).toBe("");
  });

  it("sends the next status, the bill and the CSRF token", async () => {
    const action = vi.fn<(state: StatusState, form: FormData) => Promise<StatusState>>(async () => ({}));
    render(<StatusControls billId={7} status="negotiating" csrfToken="session-token" action={action} />);
    fireEvent.change(screen.getByLabelText("Savings found (USD)"), { target: { value: "612.50" } });

    fireEvent.submit(screen.getByRole("button").closest("form")!);

    await vi.waitFor(() => expect(action).toHaveBeenCalledOnce());
    const form = action.mock.calls[0][1];
    expect([form.get("status"), form.get("billId"), form.get("csrfToken"), form.get("savedAmount")]).toEqual(["resolved", "7", "session-token", "612.50"]);
  });

  it("moves focus to the bill's progress once the move succeeds, so the new status is read out", async () => {
    render(<><dd id="bill-progress" tabIndex={-1}>Uploaded</dd><StatusControls billId={7} status="uploaded" csrfToken="t" action={noop} /></>);

    fireEvent.submit(screen.getByRole("button").closest("form")!);

    await vi.waitFor(() => expect(document.activeElement?.id).toBe("bill-progress"));
  });

  it("keeps focus where it is when the move fails", async () => {
    const action = async (): Promise<StatusState> => ({ error: "No." });
    render(<><dd id="bill-progress" tabIndex={-1}>Uploaded</dd><StatusControls billId={7} status="uploaded" csrfToken="t" action={action} /></>);
    screen.getByRole("button").focus();

    fireEvent.submit(screen.getByRole("button").closest("form")!);

    await screen.findByRole("alert");
    expect(document.activeElement).toBe(screen.getByRole("button"));
  });

  it("shows an error as an alert and keeps the savings typed", async () => {
    const action = async (): Promise<StatusState> => ({ error: "Savings must be in dollars and cents, from $0 up to the billed amount.", savedAmount: "5000" });
    show("negotiating", action);
    fireEvent.change(screen.getByLabelText("Savings found (USD)"), { target: { value: "5000" } });

    fireEvent.submit(screen.getByRole("button").closest("form")!);

    expect((await screen.findByRole("alert")).textContent).toMatch(/up to the billed amount/);
    expect((screen.getByLabelText("Savings found (USD)") as HTMLInputElement).value).toBe("5000");
  });
});
