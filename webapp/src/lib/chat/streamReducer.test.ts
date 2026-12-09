import {beforeEach, describe, expect, it} from "vitest";
import {initialStreamState, streamReducer, type StreamState} from "./streamReducer";
import {useChatStore} from "@/lib/hooks/useChatStore";
import type {ChatErrorInfo} from "./errors";

const ID_U = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";
const ID_A = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0002";
const err: ChatErrorInfo = {kind: "server", title: "t", description: "d"};

function begun(): StreamState {
    return streamReducer(initialStreamState, {
        type: "begin", streamId: "s1", topicId: "t1", userText: "hello", modelId: "m", regenerateOf: null,
    });
}

describe("streamReducer", () => {
    it("begin enters streaming with an empty draft waiting for the first delta", () => {
        const s = begun();
        expect(s).toMatchObject({status: "streaming", draftActive: true, waitingFirstDelta: true, text: "", userText: "hello", topicId: "t1"});
    });

    it("start records ids; delta appends text and clears the loading flag", () => {
        let s = begun();
        s = streamReducer(s, {type: "start", streamId: "s1", userMessageId: ID_U, assistantMessageId: ID_A, modelId: "m"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "Hel"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "lo"});
        expect(s).toMatchObject({userMessageId: ID_U, assistantMessageId: ID_A, text: "Hello", waitingFirstDelta: false});
    });

    it("done goes idle but keeps the draft visible until reset", () => {
        const s = streamReducer(begun(), {type: "done", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", draftActive: true, outcome: "done"});
        expect(streamReducer(s, {type: "reset"})).toEqual(initialStreamState);
    });

    it("stopped keeps partial text", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "stopped", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", outcome: "stopped", text: "par", draftActive: true});
    });

    it("interrupted keeps partial text and the error", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "interrupted", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", outcome: "interrupted", text: "par", error: err, draftActive: true});
    });

    it("discard drops the draft of the current stream only", () => {
        expect(streamReducer(begun(), {type: "discard", streamId: "s1"})).toEqual(initialStreamState);
        const stale = begun();
        expect(streamReducer(stale, {type: "discard", streamId: "old"})).toBe(stale);
    });

    it("startFailed hides the draft and records the error", () => {
        const s = streamReducer(begun(), {type: "startFailed", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", draftActive: false, error: err});
    });

    it("ignores actions from a stale stream", () => {
        const s = begun();
        expect(streamReducer(s, {type: "delta", streamId: "OLD", text: "x"})).toBe(s);
        expect(streamReducer(s, {type: "stopped", streamId: "OLD"})).toBe(s);
    });

    it("begin for a regenerate remembers the target user message", () => {
        const s = streamReducer(initialStreamState, {
            type: "begin", streamId: "s2", topicId: "t1", userText: "", modelId: "m", regenerateOf: ID_U,
        });
        expect(s.regenerateOf).toBe(ID_U);
    });
});

describe("useChatStore", () => {
    beforeEach(() => {
        useChatStore.setState({...initialStreamState, pendingStart: null});
    });

    it("dispatch applies the reducer", () => {
        useChatStore.getState().dispatch({type: "begin", streamId: "s", topicId: "t", userText: "q", modelId: "m", regenerateOf: null});
        expect(useChatStore.getState().status).toBe("streaming");
    });

    it("takePendingStart returns the queued start once, and only for the matching topic", () => {
        const store = useChatStore.getState();
        store.queueStart({topicId: "t1", content: "hi", modelId: "m"});
        expect(useChatStore.getState().takePendingStart("other")).toBeNull();
        expect(useChatStore.getState().takePendingStart("t1")).toEqual({topicId: "t1", content: "hi", modelId: "m"});
        expect(useChatStore.getState().takePendingStart("t1")).toBeNull();
    });
});
