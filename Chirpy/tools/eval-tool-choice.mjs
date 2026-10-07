#!/usr/bin/env node
// Checks which tool (and topic) a model picks first for a set of player
// questions, using Chirpy's real system prompt and tool schemas. Local only:
// it runs llama-server and a model Chirpy downloaded.
//
//   node Chirpy/tools/eval-tool-choice.mjs [--model <gguf>] [--server <llama-server.exe>]
//       [--tools <tools.json>] [--questions <json>] [--min <0-1>] [--port <n>]
//
// Defaults come from <CSII_USERDATAPATH>/ModsData/Chirpy, which Chirpy fills:
// tools.json is written each time the catalog is built (load a city once),
// the newest runtime/*/llama-server.exe, and the Qwen3 4B model if present.
// Temperature 0, so runs are comparable. Exits 1 below --min (default 0.8),
// judged on the first call.
//
// A question with "followUp" also checks a second turn: when the model's
// first call reads followUp.whenTopic, it gets followUp.result (a realistic
// topic result) and its next call is judged against followUp.expect. That's
// how "is X growing?" questions that start at a topic are checked to go on
// to get_trend through trendAvailableFor.

import { spawn } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const args = Object.fromEntries(
    process.argv.slice(2).reduce((pairs, arg, i, all) => (arg.startsWith("--") ? [...pairs, [arg.slice(2), all[i + 1]]] : pairs), [])
);

const userData = process.env.CSII_USERDATAPATH;
const chirpyData = userData ? path.join(userData, "ModsData", "Chirpy") : null;

function fail(message) {
    console.error(message);
    process.exit(2);
}

function newest(dir, predicate) {
    if (!dir || !fs.existsSync(dir)) return null;
    return fs
        .readdirSync(dir)
        .map((name) => path.join(dir, name))
        .filter(predicate)
        .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0];
}

const toolsFile = args.tools ?? (chirpyData && path.join(chirpyData, "tools.json"));
const questionsFile = args.questions ?? path.join(here, "eval-questions.json");
const runtimeDir = newest(chirpyData && path.join(chirpyData, "runtime"), (p) => fs.existsSync(path.join(p, "llama-server.exe")));
const server = args.server ?? (runtimeDir && path.join(runtimeDir, "llama-server.exe"));
const modelsDir = chirpyData && path.join(chirpyData, "models");
const model =
    args.model ??
    (modelsDir && fs.existsSync(path.join(modelsDir, "Qwen3-4B-Instruct-2507-Q4_K_M.gguf"))
        ? path.join(modelsDir, "Qwen3-4B-Instruct-2507-Q4_K_M.gguf")
        : newest(modelsDir, (p) => p.endsWith(".gguf")));
const port = Number(args.port ?? 18799);
const min = Number(args.min ?? 0.8);

if (!toolsFile || !fs.existsSync(toolsFile)) fail(`No tools.json (${toolsFile}). Load a city with Chirpy enabled, or pass --tools.`);
if (!server || !fs.existsSync(server)) fail("No llama-server.exe. Let Chirpy download its runtime, or pass --server.");
if (!model || !fs.existsSync(model)) fail("No model. Let Chirpy download one, or pass --model.");

const { systemPrompt, tools } = JSON.parse(fs.readFileSync(toolsFile, "utf8"));
const questions = JSON.parse(fs.readFileSync(questionsFile, "utf8"));

console.log(`model:  ${path.basename(model)}`);
console.log(`tools:  ${tools.map((t) => t.function.name).join(", ")} (${toolsFile})`);

const proc = spawn(server, ["-m", model, "--host", "127.0.0.1", "--port", String(port), "-c", "8192", "-np", "1", "--no-webui", "--reasoning", "off"], {
    cwd: path.dirname(server),
    stdio: "ignore",
});
const base = `http://127.0.0.1:${port}`;

try {
    const deadline = Date.now() + 300_000;
    for (;;) {
        if (proc.exitCode !== null) fail(`llama-server exited (${proc.exitCode})`);
        if (Date.now() > deadline) fail("llama-server didn't load the model within 5 minutes");
        try {
            if ((await fetch(`${base}/health`)).ok) break;
        } catch {
            // Not listening yet.
        }
        await new Promise((r) => setTimeout(r, 500));
    }

    const ask = async (messages) => {
        const response = await fetch(`${base}/v1/chat/completions`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ messages, tools, temperature: 0 }),
        });
        return (await response.json()).choices[0].message;
    };
    // The first tool call, its parsed arguments and whether it's one of `expect`.
    // An expectation of {"answer": true} accepts a reply with no tool call.
    const judge = (message, expect) => {
        const call = message.tool_calls?.[0];
        if (!call) {
            // Shown so a reviewer can check the answer actually uses the data.
            const text = (message.content ?? "").replace(/\s+/g, " ").trim();
            return { call: null, args: {}, picked: `(answered) ${text.slice(0, 110)}`, ok: expect.some((e) => e.answer === true) };
        }
        let args = {};
        try {
            args = JSON.parse(call.function.arguments || "{}");
        } catch {
            // Only tool-only expectations can still match.
        }
        const ok = expect.some(
            ({ tool, ...wanted }) =>
                tool === call.function.name &&
                Object.entries(wanted).every(([k, v]) => String(args[k] ?? "").toLowerCase() === String(v).toLowerCase())
        );
        return { call, args, picked: `${call.function.name}(${JSON.stringify(args)})`, ok };
    };

    let hits = 0;
    let followUps = 0;
    let followUpHits = 0;
    for (const { question, expect, followUp } of questions) {
        const messages = [
            { role: "system", content: systemPrompt },
            { role: "user", content: question },
        ];
        const first = await ask(messages);
        const { call, args, picked, ok } = judge(first, expect);
        if (ok) hits++;
        console.log(`${ok ? "ok  " : "MISS"} ${question.padEnd(48)} -> ${picked}`);

        // Two turns: when the model first reads the topic followUp names, give
        // it a realistic result (with trendAvailableFor) and check its next call.
        if (followUp && call?.function.name === "get_data" && String(args.topic).toLowerCase() === followUp.whenTopic) {
            followUps++;
            messages.push({ role: "assistant", content: first.content ?? "", tool_calls: [call] });
            messages.push({ role: "tool", tool_call_id: call.id, content: JSON.stringify(followUp.result) });
            const second = judge(await ask(messages), followUp.expect);
            if (second.ok) followUpHits++;
            console.log(`  ${second.ok ? "ok  " : "MISS"} then ${"".padEnd(43)} -> ${second.picked}`);
        }
    }

    const rate = hits / questions.length;
    console.log(`\nfirst call: ${hits}/${questions.length} (${Math.round(rate * 100)}%), minimum ${Math.round(min * 100)}%`);
    if (followUps > 0) console.log(`follow-up after a topic: ${followUpHits}/${followUps}`);
    process.exitCode = rate >= min ? 0 : 1;
} finally {
    proc.kill();
}
