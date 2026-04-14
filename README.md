# Sage — Website Usage

Open the site, unlock it, pick a model, and chat.

## Access / unlock

- If you see **Unlock Sage**, paste the password you were given and click **Unlock**.
- The password is just an API key stored in your browser (localStorage key `pa3_api_key`). If you enter a wrong one once, clear site data and try again.

## Settings (recommended)

Open **Settings** and set:

- **LLM**: default is **Local (Ollama)**.
- **Model**: pick an Ollama model (defaults to `mistral:latest` when available).
- **Use notes**: enables answers grounded in your indexed notes (look for **notes** citations).
- **Include internet**: enables web retrieval and adds **web** citations.
- **Show citations**: toggles the citations accordion under the chat.

## How “notes” and “internet” work

- With **Use notes** on, the API retrieves relevant chunks from your indexed notes and includes them as context for the LLM.
- With **Include internet** on, the API fetches a few relevant web pages and includes them as context for the LLM.
- The selected LLM (Ollama/Anthropic) does not “browse” by itself; the backend supplies the retrieved context.

## Tips

- If you change models/providers and things feel “sticky”, refresh the page.
- If the status pill shows **API down**, your browser can’t reach the backend through the same origin `/api/*` route.
