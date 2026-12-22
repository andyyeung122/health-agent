import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { LineItems, type LineItemState } from "./LineItems";

afterEach(cleanup);

const noop = vi.fn(async (): Promise<LineItemState> => ({}));
const items = [
  { id: 1, description: "MRI, left knee", amount: 0.1 },
  { id: 2, description: "Radiologist reading", amount: 0.2 },
];

function show(props: Partial<Parameters<typeof LineItems>[0]> = {}) {
  return render(<LineItems billId={7} items={items} editable csrfToken="t" add={noop} remove={noop} {...props} />);
}

describe("LineItems", () => {
  it("lists the items with a total, added in cents", () => {
    show();

    const table = screen.getByRole("table");
    expect(within(table).getByText("MRI, left knee")).toBeTruthy();
    expect(within(table).getByText("$0.10")).toBeTruthy();
    expect(within(table).getByText("$0.30")).toBeTruthy(); // 0.1 + 0.2 is 0.30000000000000004 in floating point
  });

  it("names each remove button after its item", () => {
    show();

    expect(screen.getByRole("button", { name: "Remove MRI, left knee" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Remove Radiologist reading" })).toBeTruthy();
    expect(screen.getByLabelText("Charge")).toBeTruthy();
    expect(screen.getByLabelText("Amount (USD)").getAttribute("type")).toBe("number");
  });

  it("shows no controls once the bill is past uploaded", () => {
    show({ editable: false });

    expect(screen.queryAllByRole("button")).toHaveLength(0);
    expect(screen.queryByLabelText("Charge")).toBeNull();
    expect(screen.getByText(/can no longer be changed/)).toBeTruthy();
  });

  it("says so when there are none", () => {
    show({ items: [] });

    expect(screen.queryByRole("table")).toBeNull();
    expect(screen.getByText("No line items yet.")).toBeTruthy();
  });

  it("shows an error from adding as an alert and keeps what was typed", async () => {
    const add = async (): Promise<LineItemState> => ({ error: "A bill can have at most 100 line items.", values: { description: "Lab work", amount: "12.00" } });
    show({ add });
    fireEvent.change(screen.getByLabelText("Charge"), { target: { value: "Lab work" } });
    fireEvent.change(screen.getByLabelText("Amount (USD)"), { target: { value: "12.00" } });

    fireEvent.submit(screen.getByRole("button", { name: "Add line item" }).closest("form")!);

    expect((await screen.findByRole("alert")).textContent).toBe("A bill can have at most 100 line items.");
    expect((screen.getByLabelText("Charge") as HTMLInputElement).value).toBe("Lab work");
  });

  it("moves focus to the heading once an item is removed, since its button is gone", async () => {
    show();

    fireEvent.submit(screen.getByRole("button", { name: "Remove MRI, left knee" }).closest("form")!);

    await vi.waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Line items" })));
  });

  it("sends the bill, the item and the CSRF token when removing", async () => {
    const remove = vi.fn(async (): Promise<LineItemState> => ({}));
    show({ remove, csrfToken: "session-token" });

    fireEvent.submit(screen.getByRole("button", { name: "Remove Radiologist reading" }).closest("form")!);

    await vi.waitFor(() => expect(remove).toHaveBeenCalledOnce());
    const form = (remove.mock.calls[0] as unknown[])[1] as FormData;
    expect([form.get("billId"), form.get("itemId"), form.get("csrfToken")]).toEqual(["7", "2", "session-token"]);
  });
});
