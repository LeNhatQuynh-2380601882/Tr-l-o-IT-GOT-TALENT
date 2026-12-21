from flask import Flask, session, render_template

app = Flask(__name__)


@app.route("/")
def index():
    user = session["user_id"]
    return render_template("index.html", user=user)
