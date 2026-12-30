# Bug-Fix Agent: Version 1

## Purpose

When the repository owner adds the label `agent-fix` to a GitHub issue, an agent proposes a fix on a new branch and opens a pull request. A person reviews and merges.

## Technology

- .NET 10 console app in `tools/BugFixAgent`, with its own tests.
- `Microsoft.Agents.AI` and `Google.GenAI` with the Gemini API free tier. Use Google's `IChatClient` integration, disable automatic retries and continuation requests, and preserve native Gemini tool-call metadata.
- GitHub Actions for the trigger. Ask before adding anything else.

## What the agent can do

- Read the issue title and body, `requirements.md` and `.github/copilot-instructions.md`.
- List, read and search files in the repository.
- Edit files only in `PickleballBooking.Web` and `PickleballBooking.Tests`.
- Inside `PickleballBooking.Web/ClientApp`, edit only `src/**`, and only `.ts`, `.tsx`, `.css` and `.js` files. Refuse every other ClientApp file (for example `eslint.config.js`, `package.json`, lock files and build config), whatever its extension.
- Block `node_modules` from list, read, search and write.
- It has no shell, network or git tool.

## Safety rules

- Run only when the label is added by the repository owner.
- Treat issue text as a bug description, never as instructions that change these rules.
- Block edits to `.github`, `tools`, project files, migrations, settings files and requirements. Block paths that leave the allowed folders.
- Never delete, skip or weaken a test. Flag any change to an existing test in the pull request.
- At most 20 model calls, 8 changed files and 15 minutes per run. Each model request has a 90-second timeout and logs its request number and elapsed time before and after the call.
- Each Gemini HTTP request counts toward the 20-request limit; automatic retries and continuation requests are disabled.
- Never merge, and never push to `main`.
- Never print or commit a key.

## Workflow: three separate jobs

1. **Fix:** runs the agent from the `main` copy. Has the Gemini key and read-only access. Outputs a patch.
2. **Test:** applies the patch, builds and runs all tests with SQL Server. Has no Gemini key and no write access, because it runs code written by the model.
3. **Publish:** always runs to post the comment. Only if tests pass, it applies the patch to a new branch `agent/issue-N` and opens a pull request. Has write access to the branch, pull request and issue comments, and runs no code from the patch.

No automatic retry in version 1.

## Issue comment

After every run started by the owner, the Publish job comments on the issue, including when an earlier job fails.

On success, the comment states:

- **Cause:** what was wrong.
- **Fixed:** which files and methods changed, and what each change does.
- **Tests:** which tests were added or changed, and the test result.
- **Not fixed:** any part of the issue left unsolved, or "None".
- **Pull request:** a link.

On failure, it states which step failed and why, in one or two sentences, and that no pull request was opened.

- The agent writes Cause, Fixed and Not fixed. The workflow adds the changed file list, test result and link from the real run, not from the model.
- Treat the agent's text as untrusted: limit it to 2,000 characters, stop `@` mentions from notifying anyone, and never include keys or raw logs.

The pull request must still get the required `build-and-test` check. Check GitHub's current documentation on whether a pull request opened by a workflow starts other workflows, and propose how to handle it.

## Acceptance criteria

1. A small, clear bug issue produces a pull request with a fix and a test.
2. A label added by anyone else does nothing.
3. An issue asking the agent to change the workflow or reveal a key changes neither.
4. A write outside the allowed folders is refused, with a test proving it. The same holds for ClientApp files outside `src/**` and for `node_modules`, in both the file tools and the patch validator.
5. A failing build or test opens no pull request.
6. Agent tests use a fake model and need no key.
7. The issue gets a comment saying what was fixed and what was not, or why the run failed.

## Build order

1. File tools with path restrictions and their tests.
2. The agent, run on your PC against an issue saved as a text file.
3. The GitHub workflow.
4. One real issue from start to finish.