import "server-only";

// ProblemDetails from the BFF: the validation messages if any, otherwise the title, otherwise the fallback.
export async function problemMessage(res: Response, fallback: string): Promise<string> {
  const problem = await res.json().catch(() => null);
  const messages = Object.values<string[]>(problem?.errors ?? {}).flat();
  return messages.length > 0 ? messages.join(" ") : (problem?.title ?? fallback);
}
