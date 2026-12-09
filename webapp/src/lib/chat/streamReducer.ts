import type {ChatErrorInfo} from "@/lib/chat/errors";
import type {ChatSource} from "@/lib/types/chat";

export type StreamStatus = "idle" | "streaming" | "error";
export type StreamOutcome = "none" | "done" | "stopped" | "interrupted";

export type SearchStep = {
    id: string;
    query: string;
    status: "running" | "done" | "failed";
    sources: ChatSource[];
};

export type StreamState = {
    /** Identifies the active request; actions from older requests are ignored. */
    streamId: string | null;
    status: StreamStatus;
    /** True while an optimistic user message / assistant draft should be rendered. */
    draftActive: boolean;
    topicId: string | null;
    userText: string;
    /** Set when this stream regenerates the answer to this user message. */
    regenerateOf: string | null;
    userMessageId: string | null;
    assistantMessageId: string | null;
    modelId: string | null;
    text: string;
    /** Web searches the model ran for this reply, in call order. */
    searches: SearchStep[];
    waitingFirstDelta: boolean;
    outcome: StreamOutcome;
    error: ChatErrorInfo | null;
};

export const initialStreamState: StreamState = {
    streamId: null,
    status: "idle",
    draftActive: false,
    topicId: null,
    userText: "",
    regenerateOf: null,
    userMessageId: null,
    assistantMessageId: null,
    modelId: null,
    text: "",
    searches: [],
    waitingFirstDelta: false,
    outcome: "none",
    error: null,
};

export type StreamAction =
    | {type: "begin"; streamId: string; topicId: string; userText: string; modelId: string; regenerateOf: string | null}
    | {type: "start"; streamId: string; userMessageId: string; assistantMessageId: string; modelId: string}
    | {type: "delta"; streamId: string; text: string}
    | {type: "toolStart"; streamId: string; id: string; query: string}
    | {type: "toolEnd"; streamId: string; id: string; sources: ChatSource[]; failed: boolean}
    | {type: "done"; streamId: string}
    | {type: "stopped"; streamId: string}
    | {type: "interrupted"; streamId: string; error: ChatErrorInfo}
    | {type: "startFailed"; streamId: string; error: ChatErrorInfo}
    /** Request aborted before the server accepted it: nothing to show, drop the draft (only if still current). */
    | {type: "discard"; streamId: string}
    | {type: "reset"};

/** A stream that ends cannot still be searching: close any step left running so no spinner sticks. */
function failRunningSteps(searches: SearchStep[]): SearchStep[] {
    return searches.some(step => step.status === "running")
        ? searches.map(step => step.status === "running" ? {...step, status: "failed"} : step)
        : searches;
}

export function streamReducer(state: StreamState, action: StreamAction): StreamState {
    if (action.type === "reset") return initialStreamState;

    if (action.type === "begin") {
        return {
            ...initialStreamState,
            streamId: action.streamId,
            status: "streaming",
            draftActive: true,
            topicId: action.topicId,
            userText: action.userText,
            regenerateOf: action.regenerateOf,
            modelId: action.modelId,
            waitingFirstDelta: true,
        };
    }

    if (action.streamId !== state.streamId) return state;

    switch (action.type) {
        case "start":
            return {...state, userMessageId: action.userMessageId, assistantMessageId: action.assistantMessageId, modelId: action.modelId};
        case "delta":
            return {...state, text: state.text + action.text, waitingFirstDelta: false};
        case "toolStart":
            return {...state, searches: [...state.searches, {id: action.id, query: action.query, status: "running", sources: []}]};
        case "toolEnd":
            return {
                ...state,
                searches: state.searches.map(step => step.id === action.id
                    ? {...step, status: action.failed ? "failed" : "done", sources: action.sources}
                    : step),
            };
        case "done":
            return {...state, status: "idle", outcome: "done", waitingFirstDelta: false, searches: failRunningSteps(state.searches)};
        case "stopped":
            return {...state, status: "idle", outcome: "stopped", waitingFirstDelta: false, searches: failRunningSteps(state.searches)};
        case "interrupted":
            return {...state, status: "error", outcome: "interrupted", waitingFirstDelta: false, searches: failRunningSteps(state.searches), error: action.error};
        case "discard":
            return initialStreamState;
        case "startFailed":
            return {...state, status: "error", draftActive: false, waitingFirstDelta: false, searches: failRunningSteps(state.searches), error: action.error};
    }
}
