import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { HospitalSearch, type HospitalState } from "./HospitalSearch";

afterEach(cleanup);

const source = { name: "Medicare Hospital General Information", url: "https://data.cms.gov/x", asOf: "2026-10-26" };
const hospital = (nonprofit: boolean) => ({ name: "LAKESIDE HOSPITAL", city: "CHICAGO", phone: "(312) 555-0100", nonprofit });

const search = (answer: HospitalState = {}) => {
  const action = vi.fn<(state: HospitalState, form: FormData) => Promise<HospitalState>>(async () => answer);
  render(<HospitalSearch providerName="Lakeside Hospital" csrfToken="token" action={action} />);
  return action;
};
const submit = () => fireEvent.submit(screen.getByRole("button").closest("form")!);

describe("HospitalSearch", () => {
  it("says exactly what it will send, following the fields, and sends nothing before Search", () => {
    const action = search();
    expect(screen.queryByText(/We'll send/)).toBeNull();

    fireEvent.change(screen.getByLabelText("State"), { target: { value: "IL" } });
    expect(screen.getByText(/We'll send/).textContent).toMatch(/^We'll send Lakeside Hospital and Illinois to Medicare's public data site \(data\.cms\.gov\)/);
    fireEvent.change(screen.getByLabelText(/Hospital name/), { target: { value: " Mercy " } });
    expect(screen.getByText(/We'll send/).textContent).toContain("We'll send Mercy and Illinois");
    expect(action).not.toHaveBeenCalled();
  });

  it("sends the name, state and CSRF token, and nothing else", async () => {
    const action = search();
    fireEvent.change(screen.getByLabelText("State"), { target: { value: "IL" } });
    submit();

    await vi.waitFor(() => expect(action).toHaveBeenCalledOnce());
    expect(Object.fromEntries(action.mock.calls[0][1])).toEqual({ csrfToken: "token", name: "Lakeside Hospital", state: "IL" });
  });

  it.each([
    [true, /Federal law requires this hospital to have a written financial assistance policy/],
    [false, /It may still offer help/],
  ])("nonprofit %s: says what that means, with the phone number and source", async (nonprofit, sentence) => {
    search({ result: { hospitals: [hospital(nonprofit)], more: false, source } });
    submit();

    expect(await screen.findByText(sentence)).toBeTruthy();
    expect(screen.getByRole("status").textContent).toContain("(312) 555-0100");
    expect(screen.getByRole("status").textContent).toContain("data from 2026-10-26");
    expect(screen.getByRole("link", { name: source.name }).getAttribute("href")).toBe(source.url);
  });

  it("nothing found and a source that's down read differently", async () => {
    search({ result: { hospitals: [], more: false, source } });
    submit();
    expect((await screen.findByText(/No hospital found/)).closest("[role=status]")).toBeTruthy();
    cleanup();

    search({ error: "data.cms.gov isn't answering right now." });
    submit();
    expect((await screen.findByRole("alert")).textContent).toMatch(/isn't answering/);
    expect(screen.queryByText(/No hospital found/)).toBeNull();
  });

  it("keeps what was typed and chosen after a search", async () => {
    search({ result: { hospitals: [], more: false, source } });
    fireEvent.change(screen.getByLabelText("State"), { target: { value: "IL" } });
    submit();
    await screen.findByText(/No hospital found/);
    expect((screen.getByLabelText("State") as HTMLSelectElement).value).toBe("IL");
    expect((screen.getByLabelText(/Hospital name/) as HTMLInputElement).value).toBe("Lakeside Hospital");
  });

  it("says when there are more", async () => {
    search({ result: { hospitals: [hospital(true)], more: true, source } });
    submit();
    expect(await screen.findByText(/Type more of the name/)).toBeTruthy();
  });
});
