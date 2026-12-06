---
name: tertius-issues
description: Write, organize and update Tertius GitHub issues and their project board. Use when planning a body of work, recording a follow-up, or changing the status of tracked work.
---

# Tertius issues

GitHub Issues holds the work. The Tertius project board shows its status. The files in `.tickets/` are historical research; their old status and dependency fields carry no work forward.

## Choose where the work belongs

Start with the outcome a person following the project would recognize. One issue is enough when one change delivers it. For a larger goal, give the parent issue a short explanation of why it matters. Add a native GitHub sub-issue for each outcome that someone could finish and verify independently. Look at the existing parent and its children before filing.

Put a new observation, attempted fix, measurement, or remaining step in a comment on the issue it advances. Give a follow-up its own issue when it deserves a separate decision about whether or when to do it. Investigation, implementation and testing can all belong to the same issue.

## Write for the person following the project

Name what should change in the title. In the body, describe what happens today, why it matters, and what someone could see or measure when it works. A film timestamp, short clip, or concrete example is often enough. Label a suspected cause as a hypothesis. Link lengthy measurements and implementation notes where a reader can inspect them.

For example, “Expose the first frame after a camera cut correctly” gives the reader a visible outcome. The cut at 0:28.60 and the walk through the hatch explain the difference between switching cameras and walking into daylight. A bloom-off comparison belongs in a comment on that issue if it helps settle the cause.

## Keep the board current

Add each new issue to the repository’s Tertius project. Start it in Todo. Move it to In Progress when work begins. Put a blocker or decision in a short comment that says what would allow the work to continue. When the change lands, comment with the result and evidence, close the issue and verify it is in Done. For work dropped by decision, close as not planned and give the reason. Close a parent when its outcome is settled.

If a GitHub write returns an uncertain result, read back the issue, parent relation or board item before retrying. Use the board and the native sub-issue list as the live record.
