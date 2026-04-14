# Sage

## How it works

- **Chat**: Your message is sent to the API, which calls the selected LLM (Ollama or Anthropic).
- **Notes**: When **Use notes** is enabled, the API retrieves relevant chunks from your indexed class notes and includes them as context.
- **Internet**: When **Include internet** is enabled, the API fetches a few relevant web pages and includes them as context.
- **Citations**: The UI shows citations for whatever sources were used (notes and/or web).

The LLM itself isn’t “browsing” or reading your files directly; the backend supplies retrieved context.

## Examples

- Explain the Fetch API in 5 bullets. Cite sources.
- Compare Mistral vs Qwen for coding.
- Summarize this topic and give 3 key takeaways.
- What’s the difference between RAG and fine-tuning? Keep it concise.
