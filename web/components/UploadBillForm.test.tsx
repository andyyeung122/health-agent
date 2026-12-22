import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { UploadBillForm, type UploadState } from "./UploadBillForm";

afterEach(cleanup);

const pdf = (bytes: number) => new File([new Uint8Array(bytes)], "scan.pdf", { type: "application/pdf" });

// jsdom doesn't count a file set by a test as chosen, so `required` would block a click on the button.
const submit = () => fireEvent.submit(screen.getByRole("button", { name: "Upload bill" }).closest("form")!);

function fill() {
  fireEvent.change(screen.getByLabelText("Provider"), { target: { value: "Northgate Imaging" } });
  fireEvent.change(screen.getByLabelText("What the bill is for"), { target: { value: "MRI, left knee" } });
  fireEvent.change(screen.getByLabelText("Date of service"), { target: { value: "2026-10-02" } });
  fireEvent.change(screen.getByLabelText("Amount billed (USD)"), { target: { value: "1840.00" } });
}

describe("UploadBillForm", () => {
  it("labels every field and says which files are accepted", () => {
    render(<UploadBillForm action={vi.fn()} csrfToken="t" />);

    expect(screen.getByLabelText("Date of service").getAttribute("type")).toBe("date");
    expect(screen.getByLabelText("Amount billed (USD)").getAttribute("type")).toBe("number");
    const file = screen.getByLabelText("Bill (PDF, JPEG or PNG, up to 10 MB)");
    expect(file.getAttribute("type")).toBe("file");
    expect(file.getAttribute("accept")).toBe("application/pdf,image/jpeg,image/png");
    expect(screen.getAllByRole("textbox").every((f) => f.hasAttribute("required"))).toBe(true);
  });

  it("sends the CSRF token with the form", async () => {
    const action = vi.fn<(state: UploadState, form: FormData) => Promise<UploadState>>(async () => ({}));
    render(<UploadBillForm action={action} csrfToken="session-token" />);
    fill();
    fireEvent.change(screen.getByLabelText(/^Bill/), { target: { files: [pdf(100)] } });

    submit();

    await waitFor(() => expect(action).toHaveBeenCalledOnce());
    const form = action.mock.calls[0][1];
    expect(form.get("csrfToken")).toBe("session-token");
    // The file itself can't be checked here: jsdom's FormData ignores a file set by a test. The browser check covers it.
  });

  it("shows the server's error as an alert and keeps what was typed", async () => {
    const action = async (): Promise<UploadState> => ({
      error: "The file must be a PDF, JPEG or PNG.",
      values: { providerName: "Northgate Imaging", description: "MRI, left knee", serviceDate: "2026-10-02", billedAmount: "1840.00" },
    });
    render(<UploadBillForm action={action} csrfToken="t" />);
    fill();
    fireEvent.change(screen.getByLabelText(/^Bill/), { target: { files: [pdf(100)] } });

    submit();

    expect((await screen.findByRole("alert")).textContent).toBe("The file must be a PDF, JPEG or PNG.");
    expect((screen.getByLabelText("Provider") as HTMLInputElement).value).toBe("Northgate Imaging");
    expect((screen.getByLabelText("Amount billed (USD)") as HTMLInputElement).value).toBe("1840.00");
  });

  it("refuses a file over 10 MB without sending it", async () => {
    const action = vi.fn<(state: UploadState, form: FormData) => Promise<UploadState>>(async () => ({}));
    render(<UploadBillForm action={action} csrfToken="t" />);
    fill();
    fireEvent.change(screen.getByLabelText(/^Bill/), { target: { files: [pdf(10 * 1024 * 1024 + 1)] } });

    submit();

    expect((await screen.findByRole("alert")).textContent).toBe("This file is larger than 10 MB. Choose a smaller file.");
    expect(action).not.toHaveBeenCalled();
    expect((screen.getByLabelText("Provider") as HTMLInputElement).value).toBe("Northgate Imaging");
  });
});
