# Hierarchical file structure

The `Structure` object declares the CSV business-root hierarchy; the `root` node and its ordered descendants describe how contiguous routed records are assembled into a single business unit.

## Properties
The `Structure` object supports a number of properties that control the generated code output. The following properties with a bold name are those that are more typically used (considered more important).

Property | Description
-|-
**`root`** | Business root. The corresponding [`Node`](Node.md) object. [Mandatory]
