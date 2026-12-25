import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import type { MedicineResult } from "@/lib/types";
import { MedicineSearch, type MedicineState } from "./MedicineSearch";

afterEach(cleanup);

const source = { name: "RxNorm", url: "https://www.nlm.nih.gov/x", asOf: "2026-12-07" };
const cost = { status: "ok" as const, low: 0.03189, high: 0.03189, unit: "EA", source: { name: "NADAC", url: "https://data.medicaid.gov/x", asOf: "2026-12-23" } };
const found = (over: Partial<MedicineResult> = {}): MedicineState => ({
  result: { brand: "Advil", generic: "ibuprofen 200 MG Oral Tablet", choices: [], more: false, source, pharmacyCost: cost, ...over },
});
const noPrice = (status: "notFound" | "unavailable") => ({ status, low: null, high: null, unit: null, source: null });

const search = async (answer: MedicineState, name = "advil 200 mg tablet") => {
  const action = vi.fn<(state: MedicineState, form: FormData) => Promise<MedicineState>>(async () => answer);
  render(<MedicineSearch csrfToken="token" action={action} />);
  fireEvent.change(field(), { target: { value: name } });
  expect(action).not.toHaveBeenCalled(); // typing sends nothing
  fireEvent.submit(field().closest("form")!);
  await vi.waitFor(() => expect(action).toHaveBeenCalledOnce());
  await vi.waitFor(() => expect(screen.getByRole("button", { name: "Look up medicine" })).toBeTruthy());
  return action;
};
const field = () => screen.getByLabelText("Medicine, strength and form") as HTMLInputElement;
const status = () => screen.getByRole("status").textContent;

describe("MedicineSearch", () => {
  it("says what goes to whom, and sends only the name", async () => {
    render(<MedicineSearch csrfToken="token" action={async () => ({})} />);
    expect(screen.queryByText(/We'll send/)).toBeNull();
    fireEvent.change(field(), { target: { value: " zyrtec 10 mg " } });
    expect(screen.getByText(/We'll send/).textContent).toMatch(/^We'll send zyrtec 10 mg to the National Library of Medicine .*product codes of its generic to Medicaid/);
    cleanup();

    const action = await search({});
    expect(Object.fromEntries(action.mock.calls[0][1])).toEqual({ csrfToken: "token", name: "advil 200 mg tablet" });
  });

  it("shows the generic, the pharmacist sentence, and the pharmacy cost as not the shelf price", async () => {
    await search(found());
    expect(screen.getByRole("heading", { name: "ibuprofen 200 MG Oral Tablet" })).toBeTruthy();
    expect(status()).toContain("The generic name for Advil.");
    expect(status()).toContain("Ask a pharmacist or doctor before switching.");
    expect(status()).toContain("$0.032 per tablet");
    expect(status()).toContain("not the shelf price");
    expect(status()).toContain("data from 2026-12-23");
    expect(field().value).toBe("advil 200 mg tablet");
  });

  it.each([
    ["ML", 0.02, 0.05, "x 20 MG/ML Oral Suspension", "$0.02 to $0.05 per ml"],
    ["GM", 1.5, 1.5, "x Topical Cream", "$1.50 per gram"],
    ["EA", 12, 12, "x Metered Dose Inhaler", "$12.00 each"],
    ["EA", 0.1, 0.1, "x Oral Capsule", "$0.10 per capsule"],
  ])("prices in %s from %s to %s", async (unit, low, high, generic, text) => {
    await search(found({ generic, pharmacyCost: { ...cost, unit, low, high } }));
    expect(status()).toContain(text);
  });

  it("a missing price and a price list that's down read differently, and both keep the generic", async () => {
    await search(found({ pharmacyCost: noPrice("notFound") }));
    expect(status()).toMatch(/ibuprofen 200 MG.*isn't on Medicaid's list.*may not be sold as a generic yet/);
    cleanup();
    await search(found({ pharmacyCost: noPrice("unavailable") }));
    expect(status()).toMatch(/ibuprofen 200 MG.*isn't answering right now/);
  });

  it("asks which one, and picking fills the field without searching", async () => {
    const action = await search(found({ generic: null, choices: ["ibuprofen 100 MG Oral Tablet", "ibuprofen 200 MG Oral Tablet"], more: true, pharmacyCost: null }), "advil");
    expect(status()).toContain("Advil comes in more than one strength or form.");
    expect(status()).toContain("These are the first 2.");

    fireEvent.click(screen.getByRole("button", { name: "ibuprofen 200 MG Oral Tablet" }));

    expect(field().value).toBe("ibuprofen 200 MG Oral Tablet");
    expect(document.activeElement).toBe(field());
    expect(screen.getByText(/We'll send/).textContent).toContain("ibuprofen 200 MG Oral Tablet");
    expect(action).toHaveBeenCalledOnce();
  });

  it("nothing found and a source that's down read differently", async () => {
    await search(found({ brand: null, generic: null, pharmacyCost: null }));
    expect(status()).toContain("No medicine found");
    cleanup();
    await search({ error: "rxnav.nlm.nih.gov isn't answering right now." });
    expect(screen.getByRole("alert").textContent).toMatch(/isn't answering/);
    expect(status()).toBe("");
  });
});
