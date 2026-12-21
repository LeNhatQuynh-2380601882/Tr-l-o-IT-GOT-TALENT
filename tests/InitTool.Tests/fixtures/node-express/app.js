const express = require('express');
const session = require('express-session');

const app = express();
app.use(session({ secret: process.env.SESSION_SECRET, resave: false, saveUninitialized: false }));

app.get('/', (req, res) => {
  const who = req.session.user;
  const id = req.session.user.id;
  res.render('index', { who });
});

app.listen(3000);
