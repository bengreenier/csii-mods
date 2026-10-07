import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";

// Mirrors ChirpyUISystem (C#). Group = mod id.
const G = mod.id;

// Assistant.Phase in C#, sent by name.
export type Phase = "Idle" | "NeedsDownload" | "Downloading" | "Starting" | "Ready" | "Error";

export interface Message {
    // "tool" is a lookup the model made; its text is the line to show (from C#).
    role: "user" | "assistant" | "tool" | "error";
    text: string;
}

export interface Chat {
    phase: Phase;
    message: string;
    model: string;
    pending: { label: string; size: string }[];
    download: { label: string; fraction: number; text: string };
    busy: boolean;
    waitingForModel: boolean;
    streaming: string;
    messages: Message[];
}

const EMPTY_CHAT: Chat = {
    phase: "Idle",
    message: "",
    model: "",
    pending: [],
    download: { label: "", fraction: 0, text: "" },
    busy: false,
    waitingForModel: false,
    streaming: "",
    messages: [],
};

export const isOpen$ = bindValue<boolean>(G, "isOpen", false);
export const isolateInput$ = bindValue<boolean>(G, "isolateInput", false);
export const chat$ = bindValue<Chat>(G, "chat", EMPTY_CHAT);

export const close = () => trigger(G, "close");
export const send = (text: string) => trigger(G, "send", text);
export const stop = () => trigger(G, "stop");
export const newChat = () => trigger(G, "newChat");
export const download = () => trigger(G, "download");
export const cancelSetup = () => trigger(G, "cancelSetup");
export const retry = () => trigger(G, "retry");
