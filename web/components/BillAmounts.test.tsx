import { afterEach, describe, expect, it } from "vitest";
import { cleanup, render } from "@testing-library/react";
import { BillAmounts } from "./BillAmounts";

afterEach(cleanup);

function show(billed: number, saved: number | null, status: "uploaded" | "negotiating" | "resolved" = "negotiating") {
  const { container } = render(<BillAmounts billed={billed} saved={saved} status={status} />);
  return {
    spoken: container.querySelector(".sr-only")?.textContent,
    seen: container.querySelector("[aria-hidden]")!,
    struck: container.querySelector("s")?.textContent,
  };
}

describe("BillAmounts", () => {
  it("shows the billed amount as Now before any savings", () => {
    const { spoken, seen, struck } = show(685, null, "uploaded");

    expect(spoken).toBe("Now $685.00. No savings applied yet.");
    expect(seen.textContent).toBe("Now$685.00No savings applied yet");
    expect(struck).toBeUndefined();
    expect(seen.querySelector(".text-saved")).toBeNull();
  });

  it("shows what's left, the struck-out bill and the savings once savings are applied", () => {
    const { spoken, seen, struck } = show(685, 212.35);

    expect(spoken).toBe("Now $472.65. Billed $685.00, savings applied $212.35.");
    expect(struck).toBe("$685.00");
    expect(seen.textContent).toContain("Savings applied: −$212.35");
    expect(seen.querySelector(".text-saved")?.textContent).toBe("$472.65");
  });

  it("is exact in cents", () => {
    expect(show(0.3, 0.1).spoken).toContain("Now $0.20.");
    expect(show(685.1, 0.2).spoken).toContain("Now $684.90.");
  });

  it("can reach zero", () => {
    expect(show(50, 50, "resolved").spoken).toBe("Now $0.00. Billed $50.00, savings applied $50.00.");
  });

  it("says a resolved bill had no savings, and strikes nothing out", () => {
    const { spoken, struck } = show(685, 0, "resolved");

    expect(spoken).toBe("Now $685.00. No savings found.");
    expect(struck).toBeUndefined();
  });
});
