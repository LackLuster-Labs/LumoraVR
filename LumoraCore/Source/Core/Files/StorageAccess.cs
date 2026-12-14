// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Files;

public enum StorageAccessState
{
    // nothing to ask for, or every kind of file there is already readable
    Granted,
    // not asked since the app started
    NotAsked,
    Asking,
    // the answer was no, asking again shows the question again
    Refused,
    // the answer was no and the system won't show the question again, only its settings can turn it on
    Blocked,
}

// a phone keeps the files in its shared storage behind a question to the person. the browser asks it the moment a
// folder there is opened, not at install, and says so when the answer is no - xlinka
public interface IStorageAccess
{
    // a folder the system hides files in until the person allows it
    bool Covers(string path);

    // read from any thread
    StorageAccessState State { get; }

    // puts the system question up, the answer lands in State
    void Ask();

    void OpenSettings();
}

public static class StorageAccess
{
    // null where every folder the browser shows can be read without asking
    public static IStorageAccess? Current { get; set; }
}
