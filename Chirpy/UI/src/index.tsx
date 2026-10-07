import { ModRegistrar } from "cs2/modding";
import { ErrorBoundary } from "mods/error-boundary";
import { ChatWindow } from "mods/chat-window";

const register: ModRegistrar = (moduleRegistry) => {
    moduleRegistry.append("Game", () => (
        <ErrorBoundary>
            <ChatWindow />
        </ErrorBoundary>
    ));
};

export default register;
