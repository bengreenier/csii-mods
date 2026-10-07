import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import {
    cancelSetup,
    Chat,
    chat$,
    close,
    download,
    isOpen$,
    isolateInput$,
    Message,
    newChat,
    retry,
    send,
    stop,
} from "mods/bindings";
import { useModalInput } from "mods/modal-input";
import styles from "./chat-window.module.scss";

// What the chat shows for each lookup the model makes (ChirpyUISystem.Tools.cs).
const TOOL_LABELS: Record<string, string> = {
    get_city_overview: "Checked the city overview",
    get_demand: "Checked zoning demand",
    get_budget: "Checked the budget",
    get_utilities: "Checked electricity and water",
    get_happiness_factors: "Checked what affects happiness",
    get_statistic: "Checked a city statistic",
    get_population_details: "Checked population details",
    get_services: "Checked city services",
    get_problems: "Checked the city's problems",
    get_policies: "Checked policies",
    get_tourism: "Checked tourism",
    get_weather: "Checked the weather",
};

const SUGGESTIONS = ["How is my city doing?", "What problems does my city have?", "How is my budget?", "Why is residential demand low?"];

// The chat window. It stays mounted while closed (its isolation hook must
// keep running briefly after closing; see modal-input.ts) and renders
// nothing then.
export const ChatWindow = () => {
    const isOpen = useValue(isOpen$);
    const isolate = useValue(isolateInput$);
    const backRef = useRef<(() => boolean) | null>(null);
    backRef.current = isOpen
        ? () => {
              close();
              return true;
          }
        : null;
    useModalInput(isolate, backRef);

    return isOpen ? <ChatPanel /> : null;
};

const ChatPanel = () => {
    const chat = useValue(chat$);
    const [draft, setDraft] = useState("");
    const inputRef = useRef<HTMLInputElement>(null);
    const listRef = useRef<HTMLDivElement>(null);

    useEffect(() => inputRef.current?.focus(), []);

    // Keep the newest message in view.
    useLayoutEffect(() => {
        const list = listRef.current;
        if (list) list.scrollTop = list.scrollHeight;
    }, [chat.messages.length, chat.streaming, chat.phase]);

    const canSend = !chat.busy && draft.trim().length > 0;
    const submit = (text: string) => {
        if (chat.busy || text.trim().length === 0) return;
        send(text.trim());
        setDraft("");
        inputRef.current?.focus();
    };

    const ready = chat.phase === "Ready";
    const header = ready && chat.model ? `Chirpy - ${chat.model}` : "Chirpy";

    return (
        <div className={styles.panel}>
            <div className={styles.header}>
                <div className={styles.title}>{header}</div>
                <Button variant="flat" className={styles.headerButton} onSelect={newChat} disabled={chat.messages.length === 0}>
                    New chat
                </Button>
                <Button variant="flat" className={styles.headerButton} onSelect={close}>
                    Close
                </Button>
            </div>

            <div className={styles.messages} ref={listRef}>
                {chat.messages.length === 0 && ready && <Welcome onPick={submit} />}
                {chat.messages.map((m, i) => (
                    <MessageRow key={i} message={m} />
                ))}
                {chat.streaming.length > 0 && <MessageRow message={{ role: "assistant", text: chat.streaming }} />}
                {chat.busy && chat.streaming.length === 0 && ready && <div className={styles.thinking}>Chirpy is thinking...</div>}
            </div>

            {!ready && <SetupCard chat={chat} />}

            <div className={styles.footer}>
                <input
                    ref={inputRef}
                    className={styles.input}
                    type="text"
                    value={draft}
                    placeholder="Ask Chirpy about your city..."
                    onChange={(e) => setDraft(e.target.value)}
                    onKeyDown={(e) => {
                        if (e.key === "Enter") submit(draft);
                    }}
                />
                {chat.busy ? (
                    <Button variant="flat" className={styles.sendButton} onSelect={stop}>
                        Stop
                    </Button>
                ) : (
                    <Button variant="flat" className={styles.sendButton} onSelect={() => submit(draft)} disabled={!canSend}>
                        Send
                    </Button>
                )}
            </div>
        </div>
    );
};

const Welcome = ({ onPick }: { onPick: (text: string) => void }) => (
    <div className={styles.welcome}>
        <div className={styles.welcomeText}>Hi, mayor! Ask me anything about your city. Try:</div>
        {SUGGESTIONS.map((s) => (
            <Button key={s} variant="flat" className={styles.suggestion} onSelect={() => onPick(s)}>
                {s}
            </Button>
        ))}
    </div>
);

const MessageRow = ({ message }: { message: Message }) => {
    switch (message.role) {
        case "user":
            return <div className={styles.user}>{lines(message.text)}</div>;
        case "tool":
            return <div className={styles.tool}>{TOOL_LABELS[message.text] ?? `Used ${message.text}`}</div>;
        case "error":
            return <div className={styles.error}>{lines(message.text)}</div>;
        default:
            return <div className={styles.assistant}>{lines(message.text)}</div>;
    }
};

// One block per line: line breaks inside a text node aren't kept.
const lines = (text: string) =>
    text
        .split("\n")
        // Keep one blank line between paragraphs, drop the rest.
        .filter((line, i, all) => line.trim().length > 0 || (i > 0 && i < all.length - 1 && all[i - 1].trim().length > 0))
        .map((line, i) => (
            <div key={i} className={line.trim().length === 0 ? styles.gap : undefined}>
                {line}
            </div>
        ));

// Everything before the model is ready: what to download, progress, loading, errors.
const SetupCard = ({ chat }: { chat: Chat }) => {
    switch (chat.phase) {
        case "NeedsDownload":
            return (
                <div className={styles.setup}>
                    <div className={styles.setupText}>Chirpy runs on your PC. First it needs to download:</div>
                    {chat.pending.map((p) => (
                        <div key={p.label} className={styles.setupItem}>{`${p.label} - ${p.size}`}</div>
                    ))}
                    <div className={styles.setupHint}>
                        To pick a smaller model or run on the CPU instead, go to Options, then Chirpy, before downloading.
                    </div>
                    <div className={styles.setupButtons}>
                        <Button variant="flat" className={styles.primaryButton} onSelect={download}>
                            Download
                        </Button>
                    </div>
                </div>
            );
        case "Downloading":
            return (
                <div className={styles.setup}>
                    <div className={styles.setupText}>{`Downloading ${chat.download.label}...`}</div>
                    <div className={styles.progressTrack}>
                        <div className={styles.progressBar} style={{ width: `${Math.round(chat.download.fraction * 100)}%` }} />
                    </div>
                    <div className={styles.setupHint}>{chat.download.text}</div>
                    <div className={styles.setupButtons}>
                        <Button variant="flat" className={styles.headerButton} onSelect={cancelSetup}>
                            Cancel
                        </Button>
                    </div>
                </div>
            );
        case "Error":
            return (
                <div className={styles.setup}>
                    <div className={styles.errorText}>{chat.message}</div>
                    <div className={styles.setupButtons}>
                        <Button variant="flat" className={styles.primaryButton} onSelect={retry}>
                            Try again
                        </Button>
                    </div>
                </div>
            );
        case "Starting":
            return (
                <div className={styles.setup}>
                    <div className={styles.setupText}>{`Loading ${chat.model}... This can take a minute.`}</div>
                    <div className={styles.setupButtons}>
                        <Button variant="flat" className={styles.headerButton} onSelect={cancelSetup}>
                            Cancel
                        </Button>
                    </div>
                </div>
            );
        default:
            // Idle: opening the chat starts it, so this is after a cancel, the
            // idle timeout or the settings' "Stop the model now".
            return (
                <div className={styles.setup}>
                    <div className={styles.setupText}>{chat.message || "Chirpy is stopped."}</div>
                    <div className={styles.setupButtons}>
                        <Button variant="flat" className={styles.primaryButton} onSelect={retry}>
                            Start
                        </Button>
                    </div>
                </div>
            );
    }
};
