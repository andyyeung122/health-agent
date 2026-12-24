import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { ChargeCheck, type ChargeState } from "./ChargeCheck";

afterEach(cleanup);

const source = { name: "Medicare Physician & Other Practitioners", url: "https://data.cms.gov/x", asOf: "2024" };
const items = [{ id: 1, description: "MRI", amount: 1200 }, { id: 2, description: "Reading", amount: 340.1 }];
const figures = { averageCharge: 1265.69, medicareAllowed: 129.26 };
const answer = (over: Partial<ChargeState["result"]> = {}, setting = "office"): ChargeState => ({
  result: { state: figures, national: { averageCharge: 1183.52, medicareAllowed: 153.71 }, description: null, source, ...over },
  searched: { code: "73721", state: "IL", setting },
});

const check = (result: ChargeState = {}, lineItems = items) => {
  const action = vi.fn<(state: ChargeState, form: FormData) => Promise<ChargeState>>(async () => result);
  render(<ChargeCheck items={lineItems} csrfToken="token" action={action} />);
  return action;
};
const submit = () => fireEvent.submit(screen.getByRole("button").closest("form")!);
const status = () => screen.getByRole("status").textContent;

describe("ChargeCheck", () => {
  it("says it sends only the code, and never sends the charge", async () => {
    const action = check();
    expect(screen.queryByText(/We'll send/)).toBeNull();
    fireEvent.change(screen.getByLabelText("Procedure code"), { target: { value: "j1885" } });
    expect(screen.getByText(/We'll send/).textContent).toMatch(/^We'll send only the code J1885 to Medicare's public data site/);
    fireEvent.change(screen.getByLabelText("State"), { target: { value: "IL" } });
    fireEvent.click(screen.getByLabelText("Hospital"));
    submit();

    await vi.waitFor(() => expect(action).toHaveBeenCalledOnce());
    expect(Object.fromEntries(action.mock.calls[0][1])).toEqual({ csrfToken: "token", code: "j1885", state: "IL", setting: "facility" });
  });

  it("shows both averages next to the chosen charge, the year, and that Medicare's amount isn't what you owe", async () => {
    check(answer());
    fireEvent.change(screen.getByLabelText("Which charge?"), { target: { value: "2" } });
    submit();

    expect(await screen.findByRole("row", { name: "Medicare allows $129.26 $153.71" })).toBeTruthy();
    expect(screen.getByRole("row", { name: "Providers charge $1,265.69 $1,183.52" })).toBeTruthy();
    expect(screen.getByRole("columnheader", { name: "Illinois" })).toBeTruthy();
    expect(status()).toContain("You were charged $340.10.");
    expect(status()).toContain("Medicare's amount isn't what you owe.");
    expect(status()).toContain("data from 2024");
    expect(status()).not.toContain("only the doctor's part");
  });

  it("warns that hospital figures cover only the doctor's part", async () => {
    check(answer({}, "facility"));
    submit();
    expect(await screen.findByText(/cover only the doctor's part/)).toBeTruthy();
    expect(status()).toContain("Medicare's amount isn't what you owe.");
  });

  it("falls back to the national figures, and says so", async () => {
    check(answer({ state: null }));
    submit();
    expect(await screen.findByText(/no figures for Illinois, so these are for the whole country/)).toBeTruthy();
    expect(screen.queryByRole("columnheader", { name: "Illinois" })).toBeNull();
  });

  it("nothing found and a source that's down read differently", async () => {
    check(answer({ state: null, national: null }));
    submit();
    expect(await screen.findByText(/Medicare has no figures for code 73721/)).toBeTruthy();
    cleanup();

    check({ error: "data.cms.gov isn't answering right now." });
    submit();
    expect((await screen.findByRole("alert")).textContent).toMatch(/isn't answering/);
  });

  it("keeps what was typed and chosen after a check", async () => {
    check(answer());
    fireEvent.change(screen.getByLabelText("Which charge?"), { target: { value: "2" } });
    fireEvent.change(screen.getByLabelText("State"), { target: { value: "IL" } });
    fireEvent.click(screen.getByLabelText("Hospital"));
    submit();
    await screen.findByText(/You were charged/);
    expect((screen.getByLabelText("Which charge?") as HTMLSelectElement).value).toBe("2");
    expect((screen.getByLabelText("State") as HTMLSelectElement).value).toBe("IL");
    expect((screen.getByLabelText("Hospital") as HTMLInputElement).checked).toBe(true);
  });

  it("asks for the amount when the bill has no line items", () => {
    check({}, []);
    expect(screen.queryByLabelText("Which charge?")).toBeNull();
    expect(screen.getByLabelText("What you were charged (USD)").hasAttribute("name")).toBe(false);
  });
});
