
const messagesDiv = document.getElementById("messages");
const form = document.getElementById("chat-form");
const input = document.getElementById("input");

/**
 * Chat history in OpenAI-compatible shape
 */
const history = [];

/**
 * Render a message
 */
function addMessage(role, text) {
  const div = document.createElement("div");
  div.className = `message ${role}`;
  div.textContent = text;
  messagesDiv.appendChild(div);
  messagesDiv.scrollTop = messagesDiv.scrollHeight;
}

/**
 * Send chat turn to backend
 */
async function sendMessage(text) {
  history.push({ role: "user", content: text });

  const response = await fetch("/api/chat", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ messages: history })
  });

  if (!response.ok) {
    throw new Error(`HTTP ${response.status}`);
  }

  const data = await response.json();
  const reply = data.reply || "";

  history.push({ role: "assistant", content: reply });
  addMessage("assistant", reply);
}

/**
 * Handle submit
 */
form.addEventListener("submit", async (e) => {
  e.preventDefault();
  const text = input.value.trim();
  if (!text) return;

  input.value = "";
  addMessage("user", text);

  try {
    await sendMessage(text);
  } catch (err) {
    addMessage("assistant", `⚠ Error: ${err.message}`);
  }
});

// Greeting
addMessage("assistant", "Hi! Ask me anything.");
